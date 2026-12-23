import type { ReactNode } from 'react';
import { Navigate, type RouteObject } from 'react-router';
import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { InvoicePage } from './pages/invoices/InvoicePage';
import { InvoicesPage } from './pages/invoices/InvoicesPage';
import { NewInvoicePage } from './pages/invoices/NewInvoicePage';
import { NewOrderPage } from './pages/orders/NewOrderPage';
import { OrderPage } from './pages/orders/OrderPage';
import { OrdersPage } from './pages/orders/OrdersPage';
import { NewPaymentPage } from './pages/payments/NewPaymentPage';
import { PaymentPage } from './pages/payments/PaymentPage';
import { PaymentsPage } from './pages/payments/PaymentsPage';
import { NewReceiptPage } from './pages/receipts/NewReceiptPage';
import { ReceiptPage } from './pages/receipts/ReceiptPage';
import { ReceiptsPage } from './pages/receipts/ReceiptsPage';
import { NewRequisitionPage } from './pages/requisitions/NewRequisitionPage';
import { RequisitionPage } from './pages/requisitions/RequisitionPage';
import { RequisitionsPage } from './pages/requisitions/RequisitionsPage';
import { ReturnPage } from './pages/returns/ReturnPage';
import { ReturnsPage } from './pages/returns/ReturnsPage';

/** A list, its "new" form and one record, nested so ".." in a page goes back to the list. */
function screen(path: string, list: ReactNode, one: ReactNode, create?: ReactNode): RouteObject {
  return {
    path,
    children: [
      { index: true, element: list },
      ...(create ? [{ path: 'new', element: create }] : []),
      { path: ':id', element: one },
    ],
  };
}

/**
 * Purchasing (Purchase to Pay): ziyad-21. The whole flow, in menu order: requisition → purchase order → goods
 * receipt → supplier invoice with its three-way match → supplier payment, and returns and credit notes.
 */
const purchasing: ModuleManifest = {
  id: 'purchasing',
  basePath: '/purchasing',
  title: 'title',
  menuRoles: [Roles.Purchasing, Roles.Admin],
  menu: [
    { path: 'requisitions', label: 'requisitions.title' },
    { path: 'orders', label: 'orders.title' },
    { path: 'receipts', label: 'receipts.title' },
    { path: 'invoices', label: 'invoices.title' },
    { path: 'payments', label: 'payments.title' },
    { path: 'returns', label: 'returns.title' },
  ],
  routes: [
    { index: true, element: <Navigate to="requisitions" replace /> }, // /purchasing: the flow starts there
    screen('requisitions', <RequisitionsPage />, <RequisitionPage />, <NewRequisitionPage />),
    screen('orders', <OrdersPage />, <OrderPage />, <NewOrderPage />),
    screen('receipts', <ReceiptsPage />, <ReceiptPage />, <NewReceiptPage />),
    screen('invoices', <InvoicesPage />, <InvoicePage />, <NewInvoicePage />),
    screen('payments', <PaymentsPage />, <PaymentPage />, <NewPaymentPage />),
    screen('returns', <ReturnsPage />, <ReturnPage />),
  ],
  texts: { en, tr },
};

export default purchasing;
