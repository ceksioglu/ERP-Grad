import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import {
  Button,
  DataTable,
  DateField,
  Dialog,
  Message,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  type Column,
} from '@/shared/ui';
import { closedPeriodKeys, useClosedPeriod } from './queries';
import { addDays, dayError, today, type ClosedPeriod, type ClosedPeriodMove, type ClosedPeriodRequest } from './values';

/**
 * The closed period (CORE-7): nothing can be posted on or before its last day, so figures already reported don't change
 * afterwards. Admins move that day forward; everyone else can read it.
 */
export function ClosedPeriodPage() {
  const { t } = useTranslation();
  const canClose = useCan('Admin');
  const period = useClosedPeriod();
  return (
    <div className="ui-stack">
      <PageHeader title={t('admin:closedPeriod.title')} description={t('admin:closedPeriod.description')} />
      <QueryView query={period}>
        {(details) => (
          <>
            <InForce closedThrough={details.closedThrough} />
            {canClose && <CloseSection closedThrough={details.closedThrough} />}
            <Moves moves={details.moves} />
          </>
        )}
      </QueryView>
    </div>
  );
}

function InForce({ closedThrough }: { closedThrough: ClosedPeriod['closedThrough'] }) {
  const { t } = useTranslation();
  const format = useFormat();
  return (
    <Message tone="info">
      {closedThrough
        ? t('admin:closedPeriod.inForce', {
            date: format.date(closedThrough),
            next: format.date(addDays(closedThrough, 1)),
          })
        : t('admin:closedPeriod.none')}
    </Message>
  );
}

/** Closes every day up to the one chosen. It asks first, because a closed day can't be opened again. */
function CloseSection({ closedThrough }: { closedThrough: ClosedPeriod['closedThrough'] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const save = useSave<ClosedPeriod>({
    id: 'admin.closed-period',
    refresh: [closedPeriodKeys.all],
    onSaved: () => setDay(''),
  });
  const pending = save.pending?.body as ClosedPeriodRequest | undefined;
  const [day, setDay] = useState(pending?.closedThrough ?? '');
  const [error, setError] = useState<string>();
  const [asking, setAsking] = useState(false);

  function submit(event: FormEvent) {
    event.preventDefault();
    const found = dayError(day, closedThrough, t, format);
    setError(found);
    if (!found) setAsking(true);
  }

  function close() {
    setAsking(false);
    void save.save(saveRequest('put', '/api/closed-period', { params: {}, body: { closedThrough: day } }));
  }

  return (
    <Section title={t('admin:closedPeriod.close')} description={t('admin:closedPeriod.closeDescription')}>
      <form className="ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <DateField
            label={t('admin:closedPeriod.lastDay')}
            hint={closedThrough ? t('admin:closedPeriod.lastDayHint') : t('admin:closedPeriod.firstDayHint')}
            value={day}
            min={closedThrough ? addDays(closedThrough, 1) : undefined}
            max={addDays(today(), -1)}
            onChange={(event) => {
              setDay(event.target.value);
              setError(undefined);
              save.reset();
            }}
            error={error ?? save.fieldErrors.closedThrough}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('admin:closedPeriod.close')}
          </Button>
        </SaveBar>
      </form>
      {asking && (
        <Dialog
          title={t('admin:closedPeriod.confirmTitle', { date: format.date(day) })}
          onClose={() => setAsking(false)}
          actions={
            <>
              <Button onClick={() => setAsking(false)}>{t('shared:actions.cancel')}</Button>
              <Button variant="danger" onClick={close}>
                {t('admin:closedPeriod.close')}
              </Button>
            </>
          }
        >
          {t('admin:closedPeriod.confirmMessage', { date: format.date(day) })}
        </Dialog>
      )}
    </Section>
  );
}

/** Every time an Admin moved the date, the latest first. A company closes a month at a time, so there's no paging. */
function Moves({ moves }: { moves: readonly ClosedPeriodMove[] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const columns: Column<ClosedPeriodMove>[] = [
    {
      key: 'closedThrough',
      header: t('admin:closedPeriod.lastDay'),
      nowrap: true,
      cell: (row) => format.date(row.closedThrough),
    },
    {
      key: 'closedBy',
      header: t('admin:closedPeriod.closedBy'),
      cell: (row) => `${row.closedByNo} · ${row.closedByName}`,
    },
    {
      key: 'closedAt',
      header: t('admin:closedPeriod.closedAt'),
      nowrap: true,
      cell: (row) => format.dateTime(row.closedAt),
    },
  ];
  return (
    <Section title={t('admin:closedPeriod.history')}>
      {moves.length === 0 ? (
        <p className="ui-state">{t('admin:closedPeriod.noHistory')}</p>
      ) : (
        <DataTable
          caption={t('admin:closedPeriod.history')}
          columns={columns}
          rows={moves}
          rowKey={(row) => row.closedThrough}
        />
      )}
    </Section>
  );
}
