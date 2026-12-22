import { useEmployee } from '../plans/queries';
import { employeeLabel } from './values';

/** "Ayşe Yılmaz (E-0002)", or the number alone until the name comes. */
export function EmployeeName({ id }: { id: number }) {
  const employee = useEmployee(id);
  if (!employee.data) return <>#{id}</>;
  return <>{employeeLabel(employee.data)}</>;
}
