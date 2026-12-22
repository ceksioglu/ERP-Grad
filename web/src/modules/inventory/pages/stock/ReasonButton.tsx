import { useId, useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, TextField } from '@/shared/ui';

/**
 * A button that asks why before it goes on, for taking a posting back: the API needs a reason and keeps it on the
 * reversal. Like ConfirmButton, the dialog is the last chance to stop, and `disabled` and `busy` hold in it too.
 */
export function ReasonButton({
  children,
  title,
  message,
  disabled,
  busy,
  onConfirm,
}: {
  children: ReactNode;
  title: ReactNode;
  message: ReactNode;
  disabled?: boolean;
  busy?: boolean;
  onConfirm: (reason: string) => void;
}) {
  const { t } = useTranslation();
  const formId = useId();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string>();

  function submit(event: FormEvent) {
    event.preventDefault();
    if (disabled || busy) return; // Enter in the field
    const text = reason.trim();
    if (!text) {
      setError(t('shared:fields.required'));
      return;
    }
    setOpen(false);
    onConfirm(text);
  }

  return (
    <>
      <Button
        variant="danger"
        disabled={disabled}
        busy={busy}
        onClick={() => {
          setReason('');
          setError(undefined);
          setOpen(true);
        }}
      >
        {children}
      </Button>
      {open && (
        <Dialog
          title={title}
          onClose={() => setOpen(false)}
          actions={
            <>
              <Button onClick={() => setOpen(false)}>{t('shared:actions.cancel')}</Button>
              <Button type="submit" form={formId} variant="danger" disabled={disabled || busy}>
                {children}
              </Button>
            </>
          }
        >
          <form id={formId} className="ui-stack" onSubmit={submit} noValidate>
            <p>{message}</p>
            <TextField
              label={t('inventory:takeBack.reason')}
              value={reason}
              onChange={(event) => setReason(event.target.value)}
              maxLength={500}
              error={error}
            />
          </form>
        </Dialog>
      )}
    </>
  );
}
