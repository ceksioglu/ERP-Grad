import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { Button, type ButtonVariant } from './Button';

/** A modal dialog. Escape and a click outside close it; focus starts on its last action. */
export function Dialog({
  title,
  children,
  actions,
  onClose,
}: {
  title: ReactNode;
  children: ReactNode;
  actions: ReactNode;
  onClose: () => void;
}) {
  const titleId = useId();
  const dialog = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    const buttons = dialog.current?.querySelectorAll<HTMLElement>('.ui-dialog__actions button');
    buttons?.[buttons.length - 1]?.focus();
    return () => opener?.focus();
  }, []);

  return createPortal(
    <div className="ui-overlay" onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div
        ref={dialog}
        className="ui-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        onKeyDown={(event) => event.key === 'Escape' && onClose()}
      >
        <h2 id={titleId}>{title}</h2>
        <div>{children}</div>
        <div className="ui-dialog__actions">{actions}</div>
      </div>
    </div>,
    document.body,
  );
}

/**
 * A button that asks first. Use it for actions that can't be undone: posting, approving, cancelling, retiring
 * (docs/frontend-guide.md, section 6). `disabled` and `busy` hold in the open dialog too: what it asks about can change
 * after it opened.
 */
export function ConfirmButton({
  children,
  title,
  message,
  confirmLabel,
  variant = 'secondary',
  confirmVariant = 'danger',
  disabled,
  busy,
  onConfirm,
}: {
  children: ReactNode;
  title: ReactNode;
  message: ReactNode;
  /** The confirming button's text; the opening button's text by default. */
  confirmLabel?: ReactNode;
  variant?: ButtonVariant;
  confirmVariant?: ButtonVariant;
  disabled?: boolean;
  busy?: boolean;
  onConfirm: () => void;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  return (
    <>
      <Button variant={variant} disabled={disabled} busy={busy} onClick={() => setOpen(true)}>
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
                  onConfirm();
                }}
              >
                {confirmLabel ?? children}
              </Button>
            </>
          }
        >
          {message}
        </Dialog>
      )}
    </>
  );
}
