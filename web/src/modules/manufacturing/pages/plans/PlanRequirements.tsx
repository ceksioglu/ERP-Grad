import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/format';
import { DataTable, Message, problemText, QueryView, Section, type Column } from '@/shared/ui';
import { usePlanRequirements } from './queries';
import type { Plan, PlanRequirements } from './values';

type Component = PlanRequirements['components'][number];
type SubAssembly = PlanRequirements['linesToAdd'][number];

/**
 * The materials the plan needs through every BOM level. For a draft, what approving it now would do, or why approval
 * would be refused; once approved, what approval saved, with the stock it saw then. The plan nets its needs against the
 * stock on hand less what other approved plans claim of it.
 */
export function PlanRequirementsSection({ plan }: { plan: Plan }) {
  const { t } = useTranslation();
  const format = useFormat();
  const answer = usePlanRequirements(plan.planId);
  const isDraft = plan.status === 'DRAFT';

  const components: Column<Component>[] = [
    {
      key: 'item',
      header: t('manufacturing:plans.requirements.item'),
      cell: (row) => `${row.itemCode} – ${row.itemName}`,
    },
    {
      key: 'neededBy',
      nowrap: true,
      header: t('manufacturing:plans.requirements.neededBy'),
      cell: (row) => format.date(row.neededBy),
    },
    {
      key: 'gross',
      header: t('manufacturing:plans.requirements.gross'),
      align: 'end',
      cell: (row) => format.quantity(row.grossRequirement, row.unitLabel),
    },
    {
      key: 'onHand',
      header: t('manufacturing:plans.requirements.onHand'),
      align: 'end',
      cell: (row) => format.quantity(row.onHand, row.unitLabel),
    },
    {
      key: 'claimed',
      header: t('manufacturing:plans.requirements.claimed'),
      align: 'end',
      cell: (row) => format.quantity(row.claimedByOtherPlans, row.unitLabel),
    },
    {
      key: 'planned',
      header: t('manufacturing:plans.requirements.planned'),
      align: 'end',
      cell: (row) => format.quantity(row.plannedProduction, row.unitLabel),
    },
    {
      key: 'toBuy',
      header: t('manufacturing:plans.requirements.toBuy'),
      align: 'end',
      cell: (row) =>
        row.toBuy > 0 ? (
          <strong>{format.quantity(row.toBuy, row.unitLabel)}</strong>
        ) : (
          format.quantity(0, row.unitLabel)
        ),
    },
  ];

  // A line approval adds makes a component the plan is short of, so that component's row has the unit.
  const linesToAdd = (units: ReadonlyMap<number, string>): Column<SubAssembly>[] => [
    {
      key: 'item',
      header: t('manufacturing:plans.requirements.item'),
      cell: (row) => `${row.itemCode} – ${row.itemName}`,
    },
    {
      key: 'quantity',
      header: t('manufacturing:plans.lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.plannedQuantity, units.get(row.itemId)),
    },
    {
      key: 'start',
      nowrap: true,
      header: t('manufacturing:plans.lines.start'),
      cell: (row) => format.date(row.plannedStartDate),
    },
    {
      key: 'finish',
      nowrap: true,
      header: t('manufacturing:plans.lines.finish'),
      cell: (row) => format.date(row.plannedFinishDate),
    },
  ];

  return (
    <Section
      title={t('manufacturing:plans.requirements.title')}
      description={t(`manufacturing:plans.requirements.${isDraft ? 'previewNote' : 'savedNote'}`)}
    >
      <QueryView query={answer}>
        {(data) =>
          'refusal' in data ? (
            <Message tone="warning">
              {t('manufacturing:plans.requirements.refused', { reason: problemText(data.refusal, t) })}
            </Message>
          ) : (
            <>
              {data.requirements.components.length === 0 ? (
                <p className="ui-state">{t('manufacturing:plans.requirements.empty')}</p>
              ) : (
                <DataTable
                  caption={t('manufacturing:plans.requirements.title')}
                  columns={components}
                  rows={data.requirements.components}
                  rowKey={(row) => row.itemId}
                />
              )}
              {data.requirements.linesToAdd.length > 0 && (
                <>
                  <h3>{t('manufacturing:plans.requirements.linesToAdd')}</h3>
                  <DataTable
                    caption={t('manufacturing:plans.requirements.linesToAdd')}
                    columns={linesToAdd(
                      new Map(data.requirements.components.map((row) => [row.itemId, row.unitLabel])),
                    )}
                    rows={data.requirements.linesToAdd}
                    rowKey={(row) => `${row.itemId}-${row.plannedFinishDate}`}
                  />
                </>
              )}
            </>
          )
        }
      </QueryView>
    </Section>
  );
}
