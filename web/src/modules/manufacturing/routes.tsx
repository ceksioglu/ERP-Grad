import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import { BomPage } from './pages/boms/BomPage';
import { BomsPage } from './pages/boms/BomsPage';
import { NewBomPage } from './pages/boms/NewBomPage';
import en from './locales/en.json';
import tr from './locales/tr.json';
import { NewOrderPage } from './pages/orders/NewOrderPage';
import { OrderPage } from './pages/orders/OrderPage';
import { OrdersPage } from './pages/orders/OrdersPage';
import { NewPlanPage } from './pages/plans/NewPlanPage';
import { PlanPage } from './pages/plans/PlanPage';
import { PlansPage } from './pages/plans/PlansPage';
import { LateOrdersPage } from './pages/reports/LateOrdersPage';
import { ProductionReceiptsPage } from './pages/reports/ProductionReceiptsPage';
import { ReportsPage } from './pages/reports/ReportsPage';
import { WeeklyProductionPage } from './pages/reports/WeeklyProductionPage';
import { NewRoutingPage } from './pages/routings/NewRoutingPage';
import { RoutingPage } from './pages/routings/RoutingPage';
import { RoutingsPage } from './pages/routings/RoutingsPage';
import { NewWorkCenterPage } from './pages/work-centers/NewWorkCenterPage';
import { WorkCenterPage } from './pages/work-centers/WorkCenterPage';
import { WorkCentersPage } from './pages/work-centers/WorkCentersPage';

/**
 * Production (Plan to Manufacture): ceksioglu.
 *
 * Work centres are the example screen to copy: a list with filters in the address and paging, a form for new and
 * changed records with the API's field errors, an action that asks first, and buttons only for those who can write.
 */
const manufacturing: ModuleManifest = {
  id: 'manufacturing',
  basePath: '/manufacturing',
  title: 'title',
  menuRoles: [Roles.Production, Roles.Admin],
  menu: [
    { path: 'plans', label: 'plans.title' },
    { path: 'orders', label: 'orders.title' },
    { path: 'boms', label: 'boms.title' },
    { path: 'routings', label: 'routings.title' },
    { path: 'work-centers', label: 'workCenters.title' },
    { path: 'reports', label: 'reports.title' },
  ],
  // Nested, so ".." in a page goes back to the list: links are relative to the route, not the address.
  routes: [
    {
      path: 'plans',
      children: [
        { index: true, element: <PlansPage /> },
        { path: 'new', element: <NewPlanPage /> },
        { path: ':id', element: <PlanPage /> },
      ],
    },
    {
      path: 'orders',
      children: [
        { index: true, element: <OrdersPage /> },
        { path: 'new', element: <NewOrderPage /> },
        { path: ':id', element: <OrderPage /> },
      ],
    },
    {
      path: 'boms',
      children: [
        { index: true, element: <BomsPage /> },
        { path: 'new', element: <NewBomPage /> },
        { path: ':id', element: <BomPage /> },
      ],
    },
    {
      path: 'routings',
      children: [
        { index: true, element: <RoutingsPage /> },
        { path: 'new', element: <NewRoutingPage /> },
        { path: ':id', element: <RoutingPage /> },
      ],
    },
    {
      path: 'work-centers',
      children: [
        { index: true, element: <WorkCentersPage /> },
        { path: 'new', element: <NewWorkCenterPage /> },
        { path: ':id', element: <WorkCenterPage /> },
      ],
    },
    {
      path: 'reports',
      children: [
        { index: true, element: <ReportsPage /> },
        { path: 'late-orders', element: <LateOrdersPage /> },
        { path: 'weekly-production', element: <WeeklyProductionPage /> },
        { path: 'production-receipts', element: <ProductionReceiptsPage /> },
      ],
    },
  ],
  texts: { en, tr },
};

export default manufacturing;
