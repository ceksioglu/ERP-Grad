import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { Button, Dialog, SaveBar } from '@/shared/ui';

/** A form in a dialog, with its save. It can't be sent while `blocked`: what it shows is being read again. */
export function FormDialog({
  title,
  save,
  submitLabel,
  blocked,
  onSubmit,
  onClose,
  children,
}: {
  title: string;
  save: Save<unknown>;
  submitLabel: string;
  blocked: boolean;
  onSubmit: () => void;
  onClose: () => void;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const formId = useId();
  return (
    <Dialog
      title={title}
      onClose={() => !save.locked && onClose()}
      actions={
        <>
          <Button onClick={onClose} disabled={save.locked}>
            {t('shared:actions.cancel')}
          </Button>
          <Button type="submit" form={formId} variant="primary" disabled={save.locked || blocked}>
            {submitLabel}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        className="ui-stack"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (!save.locked && !blocked) onSubmit(); // Enter in a field sends the form too
        }}
      >
        <fieldset disabled={save.locked} className="ui-form">
          {children}
        </fieldset>
        <SaveBar save={save} />
      </form>
    </Dialog>
  );
}
