import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader } from '@/shared/ui';
import { BomForm } from './BomForm';
import { bomKeys } from './queries';
import { bomValues, type NewBomRequest } from './values';

/** A new draft BOM, the item's next revision; then its page opens, to add the components. */
export function NewBomPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const [search] = useSearchParams();
  const canWrite = useCan('Write.Manufacturing');
  const save = useSave({
    id: 'manufacturing.bom.new',
    refresh: [bomKeys.lists()],
    onSaved: (created: { bomId: number }) => void navigate(`../${created.bomId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  const itemId = Number(search.get('itemId'));
  const pending = save.pending?.body as NewBomRequest | undefined;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:boms.newTitle')}
        description={t('manufacturing:boms.newDescription')}
        back=".."
      />
      <BomForm
        withItem
        initial={bomValues(pending ?? (itemId > 0 ? { itemId } : undefined), format)}
        save={save}
        submitLabel={t('manufacturing:boms.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/boms', { body }))}
      />
    </div>
  );
}
