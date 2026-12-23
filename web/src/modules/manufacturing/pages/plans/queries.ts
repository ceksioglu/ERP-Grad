import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import { ApiError, type Problem } from '@/shared/api/problems';
import type { PlanRequirements } from './values';

/** Query keys: a save reloads what it changed. */
export const planKeys = {
  all: ['manufacturing', 'plans'] as const,
  lists: () => [...planKeys.all, 'list'] as const,
  list: (query: PlanListQuery) => [...planKeys.lists(), query] as const,
  one: (id: number) => [...planKeys.all, 'one', id] as const,
  requirements: (id: number) => [...planKeys.all, 'requirements', id] as const,
  requisitions: (id: number) => [...planKeys.all, 'requisitions', id] as const,
  orderLines: (itemId: number) => [...planKeys.all, 'order-lines', itemId] as const,
};

export interface PlanListQuery {
  status?: 'DRAFT' | 'APPROVED' | 'CLOSED';
  page: number;
  pageSize: number;
}

export function usePlans(query: PlanListQuery) {
  return useQuery({
    queryKey: planKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/production-plans', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function usePlan(id: number) {
  return useQuery({
    queryKey: planKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/production-plans/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/**
 * What approving the plan would do (a draft) or did (approved and closed). A 409 is an answer here, not an error:
 * it's the reason approval would be refused now, shown in place of the preview.
 */
export type RequirementsAnswer = { requirements: PlanRequirements } | { refusal: Problem };

export function usePlanRequirements(id: number) {
  return useQuery({
    queryKey: planKeys.requirements(id),
    queryFn: async ({ signal }): Promise<RequirementsAnswer> => {
      try {
        const requirements = await read(
          (signal) => api.GET('/api/production-plans/{id}/requirements', { params: { path: { id } }, signal }),
          signal,
        );
        return { requirements };
      } catch (error) {
        if (error instanceof ApiError && error.problem.status === 409) return { refusal: error.problem };
        throw error;
      }
    },
  });
}

/** The purchase requisitions Purchasing got for the plan's shortages: at most one, made when it was approved (MFG-23). */
export function usePlanRequisitions(plan: { planId: number; status: string }) {
  return useQuery({
    queryKey: planKeys.requisitions(plan.planId),
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/purchase-requisitions', {
            params: { query: { productionPlanId: plan.planId, page: 1, pageSize: 20 } },
            signal,
          }),
        signal,
      ),
    enabled: plan.status !== 'DRAFT',
  });
}

/** Active items the company makes: what a plan line can make. */
export function useManufacturableItems() {
  return useQuery({
    queryKey: ['core', 'items', 'manufacturable'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read(
          (signal) => api.GET('/api/items', { params: { query: { manufacturable: true, ...paging } }, signal }),
          signal,
        ),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}

/** Confirmed customer order lines for the item with quantity left to plan, the oldest order first. */
export function useOrderLinesToPlan(itemId: number | null) {
  return useQuery({
    queryKey: planKeys.orderLines(itemId ?? 0),
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read(
          (signal) =>
            api.GET('/api/production-plans/order-lines', { params: { query: { itemId: itemId!, ...paging } }, signal }),
          signal,
        ),
      ),
    }),
    enabled: itemId !== null,
  });
}

/** An employee's name, for "created by" and "approved by". */
export function useEmployee(id: number | null | undefined) {
  return useQuery({
    queryKey: ['core', 'employees', 'one', id],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/employees/{id}', { params: { path: { id: id! } }, signal }), signal),
    enabled: id != null,
    staleTime: 5 * 60_000,
  });
}
