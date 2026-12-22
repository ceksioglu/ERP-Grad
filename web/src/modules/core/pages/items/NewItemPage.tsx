import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader } from '@/shared/ui';
import { ItemForm } from './ItemForm';
import { itemKeys } from './queries';
import { formValues, type ItemRequest } from './values';

/** A new item. After a reload with a save pending, the form comes back with what was being sent. */
export function NewItemPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const canWrite = useCan('Admin');
  const save = useSave({
    id: 'core.item.new',
    refresh: [itemKeys.all],
    onSaved: (created: { itemId: number }) => void navigate(`../${created.itemId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('core:items.newTitle')} back=".." />
      <ItemForm
        initial={formValues(save.pending?.body as ItemRequest | undefined, format)}
        save={save}
        submitLabel={t('core:items.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/items', { body }))}
      />
    </div>
  );
}
