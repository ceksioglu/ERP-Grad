import { json, page } from '@/test/fake-api';

// Sample answers of the Purchasing API, shaped as the API sends them, for the screens' tests.

export const supplier = {
  supplierId: 6,
  supplierCode: 'T-0006',
  supplierName: 'Doğu Metal',
  taxOffice: null,
  taxNumber: null,
  contactPerson: null,
  email: null,
  phone: null,
  address: null,
  city: null,
  paymentTermsDays: 30,
  isActive: true,
};

export const location = {
  locationId: 1,
  locationCode: 'DEPO-ANA',
  locationName: 'Main warehouse',
  locationType: 'WAREHOUSE',
  locationTypeLabel: 'Warehouse',
  isActive: true,
};

export const item = {
  itemId: 3,
  itemCode: 'BL-0001',
  itemName: 'Drawer handle',
  isPurchasable: true,
  isActive: true,
};

export const department = { departmentId: 1, departmentCode: 'DEP', departmentName: 'Warehouse', isActive: true };

export const order = {
  orderId: 8,
  orderNo: 'PO-2026-0006',
  supplierId: 6,
  supplierName: 'Doğu Metal',
  orderedOn: '2026-12-19',
  expectedOn: '2026-12-30',
  paymentTermsDays: 30,
  currencyCode: 'TRY',
  status: 'SENT',
  statusLabel: 'Sent to supplier',
  createdBy: 4,
  approvedBy: 4,
  shippingAddress: null,
  notes: null,
  netAmount: 180,
  lines: [
    {
      orderLineId: 11,
      lineNo: 1,
      requisitionLineId: null,
      itemId: 3,
      itemCode: 'BL-0001',
      itemName: 'Drawer handle',
      quantity: 10,
      unitPrice: 18,
      receivedQuantity: 0,
      openQuantity: 10,
      netAmount: 180,
    },
  ],
};

export const receipt = {
  receiptId: 6,
  receiptNo: 'GR-2026-0006',
  orderId: 8,
  orderNo: 'PO-2026-0006',
  locationId: 1,
  deliveryNoteNo: 'IRS-001',
  receivedOn: '2026-12-19',
  receivedBy: 4,
  inspectedBy: 4,
  notes: null,
  orderStatus: 'SENT',
  orderStatusLabel: 'Sent to supplier',
  lines: [
    {
      receiptLineId: 7,
      lineNo: 1,
      orderLineId: 11,
      itemId: 3,
      itemCode: 'BL-0001',
      acceptedQuantity: 8,
      rejectedQuantity: 2,
      receivedQuantity: 10,
      rejectionReason: 'Scratched surface',
      movementId: 27,
      billedQuantity: 0,
      returnedQuantity: 0,
    },
  ],
};

/** The same receipt in the SQL report (database/reports/p2p/goods-receipts.sql). */
export const reportRow = {
  receiptId: 6,
  receiptNo: 'GR-2026-0006',
  receivedOn: '2026-12-19',
  orderNo: 'PO-2026-0006',
  orderStatus: 'SENT',
  orderStatusLabel: 'Sent to supplier',
  supplierCode: 'T-0006',
  supplierName: 'Doğu Metal',
  locationCode: 'DEPO-ANA',
  deliveryNoteNo: 'IRS-001',
  lineNo: 1,
  itemCode: 'BL-0001',
  itemName: 'Drawer handle',
  acceptedQuantity: 8,
  rejectedQuantity: 2,
  rejectionReason: 'Scratched surface',
  movementId: 27,
  stockQuantityPosted: 8,
  billedQuantity: 0,
  returnedQuantity: 0,
  receivedBy: 'E-0004',
  inspectedBy: 'E-0004',
};

export const invoice = {
  invoiceId: 6,
  invoiceNo: 'FAT-001',
  orderId: 8,
  orderNo: 'PO-2026-0006',
  supplierId: 6,
  currencyCode: 'TRY',
  issuedOn: '2026-12-19',
  dueOn: '2027-01-18',
  subtotalAmount: 144,
  taxAmount: 28.8,
  totalAmount: 172.8,
  paidAmount: 0,
  creditedAmount: 0,
  refundedAmount: 0,
  balanceDue: 172.8,
  status: 'RECEIVED',
  statusLabel: 'Received',
  recordedBy: 4,
  approvedBy: null,
  lines: [
    {
      invoiceLineId: 7,
      lineNo: 1,
      receiptLineId: 7,
      itemId: 3,
      itemCode: 'BL-0001',
      quantity: 8,
      unitPrice: 18,
      taxRate: 20,
      netAmount: 144,
      taxAmount: 28.8,
    },
  ],
};

export const match = (matched: boolean) => ({
  invoiceId: 6,
  invoiceNo: 'FAT-001',
  orderNo: 'PO-2026-0006',
  matched,
  lines: [
    {
      invoiceLineId: 7,
      lineNo: 1,
      receiptLineId: 7,
      itemCode: 'BL-0001',
      orderedQuantity: 10,
      orderPrice: 18,
      acceptedQuantity: 8,
      returnedQuantity: 0,
      billedQuantity: 8,
      invoiceQuantity: 8,
      invoicePrice: matched ? 18 : 19,
      quantityVariance: 0,
      priceVariance: matched ? 0 : 1,
      amountVariance: matched ? 0 : 8,
      orderLineBilledQuantity: 8,
      orderLineKeptQuantity: 8,
      matched,
    },
  ],
  priceCreditedAmount: 0,
  priceCreditedTax: 0,
});

/** The master data every Purchasing form reads. */
export const masterData = {
  'GET /api/suppliers': () => json(200, page([supplier])),
  'GET /api/stock-locations': () => json(200, page([location])),
  'GET /api/items': () => json(200, page([item])),
  'GET /api/departments': () => json(200, page([department])),
};

/** An answer the test holds back: the lookup stays loading until `answer` is called. */
export function held() {
  let answer!: (reply: Response) => void;
  const reply = new Promise<Response>((resolve) => {
    answer = resolve;
  });
  return { reply, answer };
}
