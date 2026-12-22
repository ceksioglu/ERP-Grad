import { keepPreviousData, useQueries, useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';

type Schemas = components['schemas'];
export type RequisitionSummary = Schemas['RequisitionSummary'];
export type Requisition = Schemas['RequisitionDetails'];
export type RequisitionRequest = Schemas['RequisitionRequest'];
export type OrderSummary = Schemas['OrderSummary'];
export type Order = Schemas['OrderDetails'];
export type OrderRequest = Schemas['OrderRequest'];
export type OrderFromRequisitionRequest = Schemas['OrderFromRequisitionRequest'];
export type ReceiptSummary = Schemas['ReceiptSummary'];
export type Receipt = Schemas['ReceiptDetails'];
export type ReceiptLine = Schemas['ReceiptLineDetails'];
export type ReceiptReportRow = Schemas['ReceiptReportRow'];
export type GoodsReceiptRequest = Schemas['GoodsReceiptRequest'];
export type InvoiceSummary = Schemas['InvoiceSummary'];
export type Invoice = Schemas['InvoiceDetails'];
export type InvoiceRequest = Schemas['InvoiceRequest'];
export type ThreeWayMatch = Schemas['ThreeWayMatch'];
export type MatchLine = Schemas['MatchLine'];
export type CreditNote = Schemas['CreditNoteDetails'];
export type CreditNoteRequest = Schemas['CreditNoteRequest'];
export type PaymentSummary = Schemas['PaymentSummary'];
export type Payment = Schemas['PaymentDetails'];
export type PaymentRequest = Schemas['PaymentRequest'];
export type Return = Schemas['ReturnDetails'];
export type ReturnRequest = Schemas['ReturnRequest'];

/** Query keys. Every Purchasing save reloads everything under `all`: an approval or a receipt changes several lists. */
export const purchasingKeys = {
  all: ['purchasing'] as const,
  list: (kind: string, query: object) => ['purchasing', kind, 'list', query] as const,
  one: (kind: string, id: number) => ['purchasing', kind, 'one', id] as const,
};

/** Receipts and returns move stock, so they reload what the stock screens show too: those keep everything under this key. */
export const stockKey = ['inventory', 'stock'] as const;

/** Paging and filters of a list, as the API takes them. */
interface ListQuery {
  page: number;
  pageSize: number;
}

/**
 * Whether a list proves what it shows: read for the record now chosen (not kept from the one before it), without an
 * error, and with no newer read under way. A form that sends lines from a list waits for this.
 */
export function settled(query: { isSuccess: boolean; isPlaceholderData: boolean; isFetching: boolean }): boolean {
  return query.isSuccess && !query.isPlaceholderData && !query.isFetching;
}

export function useRequisitions(query: ListQuery & { status?: string }) {
  return useQuery({
    queryKey: purchasingKeys.list('requisitions', query),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/purchase-requisitions', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function useRequisition(id: number) {
  return useQuery({
    queryKey: purchasingKeys.one('requisitions', id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/purchase-requisitions/{id}', { params: { path: { id } }, signal }), signal),
  });
}

export function useOrders(query: ListQuery & { status?: string; supplierId?: number }, enabled = true) {
  return useQuery({
    queryKey: purchasingKeys.list('orders', query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/purchase-orders', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
    enabled,
  });
}

export function useOrder(id: number | undefined) {
  return useQuery({
    queryKey: purchasingKeys.one('orders', id ?? 0),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/purchase-orders/{id}', { params: { path: { id: id! } }, signal }), signal),
    enabled: id !== undefined,
  });
}

export function useReceipts(query: ListQuery & { orderId?: number }, enabled = true) {
  return useQuery({
    queryKey: purchasingKeys.list('receipts', query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/goods-receipts', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
    enabled,
  });
}

export function useReceipt(id: number) {
  return useQuery({
    queryKey: purchasingKeys.one('receipts', id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/goods-receipts/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** The rows the SQL report returns for one receipt: the API runs database/reports/p2p/goods-receipts.sql, as psql does. */
export function useReceiptReport(receiptId: number) {
  return useQuery({
    queryKey: [...purchasingKeys.one('receipts', receiptId), 'report'],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/goods-receipts/report', { params: { query: { receiptId } }, signal }), signal),
  });
}

/**
 * Every receipt of an order with its lines: what an invoice can bill. The list hook keeps the previous order's
 * receipts while the next ones load; here they count as loading, so no line of another order is ever offered.
 */
export function useOrderReceipts(orderId: number | undefined) {
  const receipts = useReceipts({ orderId, page: 1, pageSize: 200 }, orderId !== undefined);
  const details = useQueries({
    queries: (receipts.isPlaceholderData ? [] : (receipts.data?.items ?? [])).map((receipt) => ({
      queryKey: purchasingKeys.one('receipts', receipt.receiptId),
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        read(
          (signal) => api.GET('/api/goods-receipts/{id}', { params: { path: { id: receipt.receiptId } }, signal }),
          signal,
        ),
    })),
  });
  const failed = [receipts, ...details].filter((query) => query.isError);
  return {
    isPending: receipts.isPending || receipts.isPlaceholderData || details.some((query) => query.isPending),
    isError: failed.length > 0,
    /** Every receipt of this order was read: a new invoice can be sent. */
    isSettled: settled(receipts) && details.every((query) => query.isSuccess && !query.isFetching),
    isFetching: receipts.isFetching || details.some((query) => query.isFetching),
    receipts: details.flatMap((query) => (query.data ? [query.data] : [])),
    /** Reads what failed again. */
    retry: () => void Promise.all(failed.map((query) => query.refetch())),
  };
}

export function useInvoices(
  query: ListQuery & { status?: string; supplierId?: number; orderId?: number },
  enabled = true,
) {
  return useQuery({
    queryKey: purchasingKeys.list('invoices', query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/supplier-invoices', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
    enabled,
  });
}

export function useInvoice(id: number | undefined) {
  return useQuery({
    queryKey: purchasingKeys.one('invoices', id ?? 0),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/supplier-invoices/{id}', { params: { path: { id: id! } }, signal }), signal),
    enabled: id !== undefined,
  });
}

export function useThreeWayMatch(id: number) {
  return useQuery({
    queryKey: [...purchasingKeys.one('invoices', id), 'match'],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/supplier-invoices/{id}/three-way-match', { params: { path: { id } }, signal }),
        signal,
      ),
  });
}

export function useCreditNotes(invoiceId: number) {
  return useQuery({
    queryKey: [...purchasingKeys.one('invoices', invoiceId), 'credit-notes'],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/supplier-invoices/{id}/credit-notes', { params: { path: { id: invoiceId } }, signal }),
        signal,
      ),
  });
}

export function usePayments(query: ListQuery & { supplierId?: number; invoiceId?: number }) {
  return useQuery({
    queryKey: purchasingKeys.list('payments', query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/supplier-payments', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function usePayment(id: number) {
  return useQuery({
    queryKey: purchasingKeys.one('payments', id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/supplier-payments/{id}', { params: { path: { id } }, signal }), signal),
  });
}

export function useReturns(query: ListQuery & { orderId?: number }) {
  return useQuery({
    queryKey: purchasingKeys.list('returns', query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/purchase-returns', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function useReturn(id: number) {
  return useQuery({
    queryKey: purchasingKeys.one('returns', id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/purchase-returns/{id}', { params: { path: { id } }, signal }), signal),
  });
}

// Master data for the forms and for names in lists. 200 is more than the company has of each.
const masterData = { staleTime: 5 * 60_000 };
const all = { page: 1, pageSize: 200 };

export function useSuppliers() {
  return useQuery({
    queryKey: ['core', 'suppliers', 'active'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/suppliers', { params: { query: all }, signal }), signal),
    ...masterData,
  });
}

export function useItems() {
  return useQuery({
    queryKey: ['core', 'items', 'active'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/items', { params: { query: all }, signal }), signal),
    ...masterData,
  });
}

export function useLocations() {
  return useQuery({
    queryKey: ['inventory', 'stock-locations', 'active'],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock-locations', { params: { query: all }, signal }), signal),
    ...masterData,
  });
}

export function useDepartments() {
  return useQuery({
    queryKey: ['core', 'departments', 'active'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/departments', { params: { query: all }, signal }), signal),
    ...masterData,
  });
}

/** Names by id, for the lists that only carry ids. */
export function useNames() {
  const suppliers = useSuppliers();
  const departments = useDepartments();
  const locations = useLocations();
  return {
    supplier: (id: number) => {
      const found = suppliers.data?.items.find((supplier) => supplier.supplierId === id);
      return found ? found.supplierName : `#${id}`;
    },
    department: (id: number) => {
      const found = departments.data?.items.find((department) => department.departmentId === id);
      return found ? `${found.departmentCode} – ${found.departmentName}` : `#${id}`;
    },
    location: (id: number) => {
      const found = locations.data?.items.find((location) => location.locationId === id);
      return found ? found.locationCode : `#${id}`;
    },
  };
}
