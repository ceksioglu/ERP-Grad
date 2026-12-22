import type { components } from '@/shared/api/generated/schema';

export type Department = components['schemas']['DepartmentDetails'];
export type DepartmentRequest = components['schemas']['DepartmentRequest'];

/** The form's values: text as typed. */
export interface Values {
  code: string;
  name: string;
  description: string;
  location: string;
  parentId: string;
}

/** The form's values from a saved department, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<DepartmentRequest> | undefined): Values {
  return {
    code: source?.departmentCode ?? '',
    name: source?.departmentName ?? '',
    description: source?.description ?? '',
    location: source?.location ?? '',
    parentId: source?.parentDepartmentId == null ? '' : String(source.parentDepartmentId),
  };
}

/**
 * The departments a department can sit under: not itself, and none of the departments below it, which would close a
 * loop (the API refuses that with department_loop).
 */
export function possibleParents(all: readonly Department[], departmentId?: number): Department[] {
  if (departmentId === undefined) return [...all];
  const below = new Set([departmentId]);
  for (let grew = true; grew;) {
    grew = false;
    for (const department of all) {
      if (
        department.parentDepartmentId != null &&
        below.has(department.parentDepartmentId) &&
        !below.has(department.departmentId)
      ) {
        below.add(department.departmentId);
        grew = true;
      }
    }
  }
  return all.filter((department) => !below.has(department.departmentId));
}
