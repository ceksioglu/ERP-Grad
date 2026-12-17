import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import en from './locales/en.json';
import tr from './locales/tr.json';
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
  menu: [{ path: 'shipment-documents', label: 'shipmentDocument.title' }],
  routes: [{ path: 'shipment-documents', element: <ShipmentDocumentPage /> }],
  texts: { en, tr },
};

export default sales;
