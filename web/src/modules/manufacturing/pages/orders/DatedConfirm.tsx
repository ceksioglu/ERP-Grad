import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, DateField, Dialog, type ButtonVariant } from '@/shared/ui';

/**
 * Asks first, like ConfirmButton, and asks for the day it happened: empty means today, as the API does. For status
 * changes that a later day can refuse, such as starting an order after material was issued to it (MFG-14). `disabled`
 * and `busy` hold in the open dialog too.
 */
export function DatedConfirm({
  children,
  title,
  message,
  hint,
  variant = 'secondary',
  confirmVariant = 'primary',
  disabled,
  busy,
  onConfirm,
}: {
  children: ReactNode;
  title: ReactNode;
  message: ReactNode;
  hint: ReactNode;
  variant?: ButtonVariant;
  confirmVariant?: ButtonVariant;
  disabled?: boolean;
  busy?: boolean;
  onConfirm: (date: string | null) => void;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [date, setDate] = useState('');
  return (
    <>
      <Button
        variant={variant}
        disabled={disabled}
        busy={busy}
        onClick={() => {
          setDate('');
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
              <Button
                variant={confirmVariant}
                disabled={disabled || busy}
                onClick={() => {
                  setOpen(false);
                  onConfirm(date || null);
                }}
              >
                {children}
              </Button>
            </>
          }
        >
          <div className="ui-stack">
            <p>{message}</p>
            <DateField
              label={t('manufacturing:orders.date')}
              hint={hint}
              optional
              value={date}
              onChange={(event) => setDate(event.target.value)}
            />
          </div>
        </Dialog>
      )}
    </>
  );
}
