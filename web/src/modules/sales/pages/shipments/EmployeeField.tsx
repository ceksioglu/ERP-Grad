import { useTranslation } from 'react-i18next';
import { SelectField } from '@/shared/ui';
import { useEmployees } from './queries';
import { employeeName } from './values';

/** Who completes the shipment. The API checks that they have a Sales or Admin account; the list can't tell. */
export function EmployeeField({
  value,
  onChange,
  except,
  error,
}: {
  value: string;
  onChange: (event: { target: { value: string } }) => void;
  /** Left out of the choices: who has it now. */
  except?: number;
  error?: string;
}) {
  const { t } = useTranslation();
  const employees = useEmployees().data ?? [];
  return (
    <SelectField
      label={t('sales:shipments.responsible')}
      hint={t('sales:shipments.responsibleHint')}
      value={value}
      onChange={onChange}
      placeholder={t('sales:shipments.chooseEmployee')}
      options={employees
        .filter(
          (employee) => String(employee.employeeId) === value || (employee.isActive && employee.employeeId !== except),
        )
        .map((employee) => ({
          value: String(employee.employeeId),
          label: `${employee.employeeNo} – ${employeeName(employee)}`,
        }))}
      error={error}
    />
  );
}
