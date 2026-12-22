import type { components } from '@/shared/api/generated/schema';
import type { Order, OrderLine } from '../orders/values';

type View = components['schemas']['ShipmentDocumentView'];
/** The API always sends these; its description only marks them optional. */
type Sent =
  | 'documentId'
  | 'shipmentNumber'
  | 'orderLineId'
  | 'locationId'
  | 'preparedQuantity'
  | 'createdBy'
  | 'responsibleEmployeeId';
export type ShipmentDocument = View & Required<Pick<View, Sent>>;
export type PrepareRequest = components['schemas']['PrepareShipmentInput'];
export type CompleteRequest = components['schemas']['CompleteShipmentInput'];
export type HandOverRequest = components['schemas']['ReassignShipmentInput'];
export type ReverseRequest = components['schemas']['ShipmentReversalInput'];
export type Employee = components['schemas']['EmployeeView'];
export type Location = components['schemas']['LocationDetails'];
export type Unit = components['schemas']['ItemUnitDetails'];

/** Prepared, but not shipped yet: stock hasn't moved. */
export const isOpen = (document: ShipmentDocument) => document.shipmentId == null;

const leftToShip = (line: OrderLine) => line.progress?.remainingToShipQuantity ?? 0;

/** Only a confirmed order ships; a cancelled one keeps its shipments to look at. */
const isShippable = (order: Order) => order.status === 'CONFIRMED';

/** The lines a shipment can be prepared for: some of it is left. An order dated later can be prepared already. */
export const shippableLines = (order: Order) =>
  isShippable(order) ? order.lines.filter((line) => leftToShip(line) > 0) : [];

/** The order's date when it's still to come, by the API's clock: nothing leaves before it. */
export const shipsFrom = (order: Order) =>
  shippableLines(order).some((line) => line.progress!.shipmentDate < order.orderedOn) ? order.orderedOn : undefined;

/** Who is signed in, for what they may do with a prepared shipment. */
export interface Actor {
  employeeId: number;
  isAdmin: boolean;
}

/** Only the responsible person completes a shipment, and only while the API says its line can ship today. */
export const canComplete = (order: Order, document: ShipmentDocument, actor: Actor) =>
  isOpen(document) &&
  document.responsibleEmployeeId === actor.employeeId &&
  order.lines.some((line) => line.orderLineId === document.orderLineId && line.progress?.canShip === true);

/** Its preparer or an Admin can make someone else responsible, until it's shipped. */
export const canHandOver = (order: Order, document: ShipmentDocument, actor: Actor) =>
  isShippable(order) && isOpen(document) && (document.createdBy === actor.employeeId || actor.isAdmin);

/**
 * A whole shipment can be taken back while nothing on its line is invoiced: all that shipped can still be. After that,
 * goods come back with a return on their invoice.
 */
export function canReverse(order: Order, document: ShipmentDocument) {
  const progress = order.lines.find((line) => line.orderLineId === document.orderLineId)?.progress;
  return (
    isShippable(order) &&
    !isOpen(document) &&
    !document.isReversed &&
    progress != null &&
    progress.shippedQuantity > 0 &&
    progress.availableToInvoiceQuantity === progress.shippedQuantity
  );
}

/** How much of a line is left to ship, and how much of that is already in prepared shipments. */
export function lineShipping(line: OrderLine, documents: readonly ShipmentDocument[]) {
  const prepared = documents
    .filter((document) => document.orderLineId === line.orderLineId && isOpen(document))
    .reduce((sum, document) => sum + document.preparedQuantity, 0);
  // Quantities have 3 decimals; adding them as numbers can leave a tail.
  const round = (value: number) => Math.round(value * 1000) / 1000;
  return {
    left: leftToShip(line),
    prepared: round(prepared),
    toPrepare: Math.max(round(leftToShip(line) - prepared), 0),
  };
}

export const employeeName = (employee: Employee) => `${employee.firstName} ${employee.lastName}`;

export const shipmentLabelPath = (orderId: number, documentId: number) =>
  `/sales/orders/${orderId}/shipment-documents/${documentId}/label`;
