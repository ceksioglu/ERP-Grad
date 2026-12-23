import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { masterData } from '../../test/data';

const requisition = {
  requisitionId: 9,
  requisitionNo: 'PR-2026-0009',
  departmentId: 1,
  productionPlanId: null,
  requestedBy: 4,
  requestedOn: '2026-12-19',
  requiredBy: '2026-12-30',
  priority: 'HIGH',
  priorityLabel: 'High',
  status: 'APPROVED',
  statusLabel: 'Approved',
  approvedBy: 4,
  notes: null,
  lines: [
    {
      requisitionLineId: 1,
      lineNo: 1,
      itemId: 3,
      itemCode: 'BL-0001',
      itemName: 'Drawer handle',
      quantity: 10,
      estimatedUnitCost: null,
    },
  ],
};

describe('requisitions', () => {
  it('lists them with the department name', async () => {
    fakeApi({ ...masterData, 'GET /api/purchase-requisitions': () => json(200, page([requisition])) });
    renderApp('/purchasing/requisitions', [Roles.Purchasing]);
    expect(await screen.findByRole('link', { name: 'PR-2026-0009' })).toBeInTheDocument();
    expect(await screen.findByText('DEP – Warehouse')).toBeInTheDocument();
  });

  it('opens at the module address', async () => {
    fakeApi({ ...masterData, 'GET /api/purchase-requisitions': () => json(200, page([requisition])) });
    const { router } = renderApp('/purchasing', [Roles.Purchasing]);
    expect(await screen.findByRole('link', { name: 'PR-2026-0009' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/purchasing/requisitions');
  });

  it('saves a new draft with its lines', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...masterData,
      'POST /api/purchase-requisitions': () => json(200, { ...requisition, status: 'DRAFT' }),
      'GET /api/purchase-requisitions/{id}': () => json(200, { ...requisition, status: 'DRAFT' }),
    });
    const { router } = renderApp('/purchasing/requisitions/new', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'BL-0001 – Drawer handle' });
    await screen.findByRole('option', { name: 'DEP – Warehouse' });
    await user.selectOptions(screen.getByLabelText('Department'), 'DEP – Warehouse');
    await user.type(screen.getByLabelText('Needed by'), '2026-12-30');
    await user.selectOptions(screen.getByLabelText('Item'), 'BL-0001 – Drawer handle');
    await user.type(screen.getByLabelText('Quantity'), '10');
    await user.click(screen.getByRole('button', { name: 'Save draft' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/requisitions/9'));
    expect(server.to('POST', '/api/purchase-requisitions')[0]!.body).toEqual({
      departmentId: 1,
      requiredBy: '2026-12-30',
      priority: 'MEDIUM',
      notes: null,
      lines: [{ itemId: 3, quantity: 10, estimatedUnitCost: null }],
    });
  });

  it('orders an approved requisition from a supplier and opens the new order', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...masterData,
      'GET /api/purchase-requisitions/{id}': () => json(200, requisition),
      'POST /api/purchase-requisitions/{requisitionId}/purchase-orders': () => json(200, { orderId: 8 }),
      'GET /api/purchase-orders/{id}': () => json(404, {}),
    });
    const { router } = renderApp('/purchasing/requisitions/9', [Roles.Purchasing]);
    await screen.findByRole('option', { name: 'Doğu Metal' });
    expect(screen.queryByRole('button', { name: 'Submit for approval' })).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Supplier'), 'Doğu Metal');
    await user.click(screen.getByRole('button', { name: 'Create purchase order' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/orders/8'));
    expect(server.writes()[0]!.body).toEqual({ supplierId: 6, expectedOn: null });
  });
});
