import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { Button, PageHeader, SaveBar, SelectField } from '@/shared/ui';
import { useManufacturableItems } from '../plans/queries';
import { routingKeys } from './queries';

/** A new draft routing, the item's next revision; then its page opens, to add the steps. */
export function NewRoutingPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [search] = useSearchParams();
  const canWrite = useCan('Write.Manufacturing');
  const items = useManufacturableItems();
  const save = useSave({
    id: 'manufacturing.routing.new',
    refresh: [routingKeys.lists()],
    onSaved: (created: { routingId: number }) => void navigate(`../${created.routingId}`, { replace: true }),
  });
  const pending = save.pending?.body as { itemId?: number } | undefined;
  const fromAddress = Number(search.get('itemId'));
  const [itemId, setItemId] = useState(String(pending?.itemId ?? (fromAddress > 0 ? fromAddress : '')));
  const [error, setError] = useState<string>();

  if (!canWrite) return <Navigate to=".." replace />;

  function submit(event: FormEvent) {
    event.preventDefault();
    setError(itemId ? undefined : t('shared:fields.required'));
    if (!itemId) return;
    void save.save(saveRequest('post', '/api/routings', { body: { itemId: Number(itemId) } }));
  }

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:routings.newTitle')}
        description={t('manufacturing:routings.newDescription')}
        back=".."
      />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('manufacturing:routings.fields.item')}
            hint={t('manufacturing:routings.fields.itemHint')}
            value={itemId}
            onChange={(event) => setItemId(event.target.value)}
            options={(items.data?.items ?? []).map((item) => ({
              value: String(item.itemId),
              label: `${item.itemCode} – ${item.itemName}`,
            }))}
            placeholder={t('manufacturing:boms.fields.chooseItem')}
            error={error ?? save.fieldErrors.itemId}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('manufacturing:routings.create')}
          </Button>
        </SaveBar>
      </form>
    </div>
  );
}
