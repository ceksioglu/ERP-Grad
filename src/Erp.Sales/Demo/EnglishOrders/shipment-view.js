import { canCompleteShipment, canReassignShipment, shipmentPath, validShipmentId, verifiedShipment } from '/shipment.js';

function el(tag, text = '', css = '') {
  const node = document.createElement(tag);
  if (text) node.textContent = text;
  if (css) node.className = css;
  return node;
}
function button(text, fn, css = 'button ghost') {
  const node = el('button', text, css);
  node.type = 'button';
  node.addEventListener('click', fn);
  return node;
}

export function shipmentView({ request, openWrite, canWrite, getContext, employeeId, isAdmin,
  getSavedDocumentId, rememberDocument, onExpired }) {
  // Only this text is printed. The normal screen's customer/order/account details are never on the label.
  const printLabel = el('div', '', 'shipment-label-sheet');
  printLabel.id = 'shipment-label-sheet';
  printLabel.setAttribute('aria-hidden', 'true');
  document.body.append(printLabel);
  window.addEventListener('afterprint', () => {
    document.body.classList.remove('shipping-label-print');
    printLabel.replaceChildren();
  });
  let controller = null, writeButtons = [], version = 0;
  function detach() {
    version++;
    controller?.abort();
    controller = null;
    writeButtons = [];
    document.body.classList.remove('shipping-label-print');
    printLabel.replaceChildren();
  }
  const syncButtons = () => writeButtons.forEach(control => { control.disabled = !canWrite(); });
  function attach(order) {
    detach();
    const panel = el('section', '', 'shipment-panel');
    panel.setAttribute('aria-label', 'Numbered shipment documents');
    panel.append(el('h3', 'Shipment documents'), el('p',
      'Prepare a numbered document on an order line before dispatch. Enter a document ID to reopen it. Stock changes only when the responsible employee completes it.',
      'muted'));
    if (order.status !== 'CONFIRMED') return panel;
    const form = el('form', '', 'shipment-find');
    const label = el('label', 'Shipment document ID', 'write-field');
    const input = el('input');
    input.setAttribute('aria-label', 'Shipment document ID');
    input.type = 'number'; input.min = '1'; input.max = '2147483647'; input.step = '1'; input.required = true;
    label.append(input);
    const submit = el('button', 'Open shipment document', 'button ghost');
    submit.type = 'submit';
    form.append(label, submit);
    const status = el('p', '', 'muted');
    status.setAttribute('role', 'status');
    const details = el('div', '', 'shipping-document');
    panel.append(form, status, details);

    const mount = version;
    let attempt = 0;
    async function load(id) {
      if (!validShipmentId(id) || mount !== version) return;
      const wanted = ++attempt;
      controller?.abort();
      const ac = new AbortController();
      controller = ac;
      input.value = id;
      status.textContent = 'Reading shipment document…';
      details.replaceChildren();
      writeButtons = [];
      try {
        const found = await request(shipmentPath(order.orderId, id), { signal: ac.signal, context: getContext() ?? undefined });
        if (mount !== version || attempt !== wanted) return;
        const doc = verifiedShipment(found, order.orderId, id);
        if (!doc || !order.lines.some(line => line.orderLineId === doc.orderLineId))
          throw new Error('The returned record did not match this order and document.');
        rememberDocument(doc.orderId, doc.documentId);
        status.textContent = doc.shipmentId === null ? 'Prepared · inventory has not moved.' : 'Completed · stock posting is linked.';
        const title = el('h4', doc.shipmentNumber);
        title.dataset.shipmentNumber = doc.shipmentNumber;
        const summary = [
          ['Line ID', '#' + doc.orderLineId], ['Stock location', '#' + doc.locationId],
          ['Prepared quantity', String(doc.preparedQuantity)], ['Prepared by employee', '#' + doc.createdBy],
          ['Responsible employee', '#' + doc.responsibleEmployeeId],
          ...(doc.shipmentId === null ? [] : [
            ['Actual quantity', String(doc.actualQuantity)], ['Completed by employee', '#' + doc.completedBy],
            ['Completion day', doc.completedOn], ['Posted shipment', '#' + doc.shipmentId],
          ]),
        ];
        const data = el('dl', '', 'metadata');
        for (const [key, value] of summary) {
          const row = el('div');
          row.append(el('dt', key), el('dd', value));
          data.append(row);
        }
        const tools = el('div', '', 'shipment-actions');
        tools.append(button('Print shipment label', () => {
          printLabel.replaceChildren(el('p', 'SHIPMENT'), el('strong', doc.shipmentNumber));
          document.body.classList.add('shipping-label-print');
          window.print();
        }));
        if (canCompleteShipment(doc, employeeId())) {
          const complete = button('Complete this shipment', () => openWrite('complete-shipment', order, doc), 'button primary');
          writeButtons.push(complete); tools.append(complete);
        } else if (doc.shipmentId === null) {
          tools.append(el('p', 'Only the current responsible employee can complete this document.', 'muted'));
        }
        if (canReassignShipment(doc, employeeId(), isAdmin())) {
          const reassign = button('Change responsible employee', () => openWrite('reassign-shipment', order, doc));
          writeButtons.push(reassign); tools.append(reassign);
        }
        details.append(title, data, tools);
        syncButtons();
      } catch (error) {
        if (mount !== version || attempt !== wanted || error.name === 'AbortError') return;
        if (error.status === 401) return onExpired();
        status.textContent = error.status === 404
          ? 'This document ID was not found on the selected order.' : error.message;
      }
    }
    form.addEventListener('submit', event => {
      event.preventDefault();
      void load(Number(input.value));
    });
    const saved = getSavedDocumentId(order.orderId);
    if (saved !== null) void load(saved); // A bound reference reopens with GET only, including after sign-in/reload.
    return panel;
  }
  return { attach, detach, syncButtons };
}
