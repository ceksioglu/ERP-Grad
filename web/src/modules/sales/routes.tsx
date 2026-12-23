import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { InvoicePage } from './pages/invoices/InvoicePage';
import { PaymentReceiptPage } from './pages/invoices/PaymentReceiptPage';
import { NewInvoicePage } from './pages/invoices/NewInvoicePage';
import { NewReturnPage } from './pages/returns/NewReturnPage';
import { NewOrderPage } from './pages/orders/NewOrderPage';
import { OrderPage } from './pages/orders/OrderPage';
import { OrdersPage } from './pages/orders/OrdersPage';
import { ShipmentLabelPage } from './pages/shipments/ShipmentLabelPage';
import { WeeklySalesPage } from './pages/weekly-report/WeeklySalesPage';
import { ShipmentDocumentPage } from './pages/shipment-documents/ShipmentDocumentPage';

/**
 * Sales (Order to Cash): gmgunel.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules; modules/manufacturing has an example to copy.
 */
const sales: ModuleManifest = {
  id: 'sales',
  basePath: '/sales',
  title: 'title',
  menuRoles: [Roles.Sales, Roles.Admin],
  menu: [
    { path: 'orders', label: 'orders.title' },
    { path: 'shipment-documents', label: 'shipmentDocument.title' },
    { path: 'weekly-report', label: 'weeklyReport.title' },
  ],
  // Nested, so ".." in a page goes back to the list.
  routes: [
    {
      path: 'orders',
      children: [
        { index: true, element: <OrdersPage /> },
        { path: 'new', element: <NewOrderPage /> },
        {
          path: ':id',
          children: [
            { index: true, element: <OrderPage /> },
            { path: 'invoices/new', element: <NewInvoicePage /> },
            {
              path: 'invoices/:invoiceId',
              children: [
                { index: true, element: <InvoicePage /> },
                { path: 'return', element: <NewReturnPage /> },
                { path: 'payments/:paymentId', element: <PaymentReceiptPage /> },
              ],
            },
          ],
        },
      ],
    },
    { path: 'orders/:id/shipment-documents/:documentId/label', element: <ShipmentLabelPage /> },
    { path: 'shipment-documents', element: <ShipmentDocumentPage /> },
    { path: 'weekly-report', element: <WeeklySalesPage /> },
  ],
  texts: { en, tr },
};

export default sales;
