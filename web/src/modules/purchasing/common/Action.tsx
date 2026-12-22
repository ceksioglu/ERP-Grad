import type { ReactNode } from 'react';
import type { Save, TypedSaveRequest } from '@/shared/api/saves';
import { ConfirmButton, type ButtonVariant } from '@/shared/ui';

/**
 * A status change that can't be undone (approve, send, cancel, …): it asks first, then saves through the record's
 * action save, so a lost answer gets Retry with the same key.
 */
export function Action<Data>({
  save,
  request,
  title,
  message,
  variant = 'secondary',
  children,
  blocked = false,
}: {
  save: Save<Data>;
  request: () => TypedSaveRequest<Data>;
  title: ReactNode;
  message: ReactNode;
  variant?: ButtonVariant;
  children: ReactNode;
  blocked?: boolean;
}) {
  return (
    <ConfirmButton
      variant={variant}
      confirmVariant={variant === 'danger' ? 'danger' : 'primary'}
      disabled={save.locked || blocked}
      title={title}
      message={message}
      onConfirm={() => {
        if (!save.locked && !blocked) void save.save(request());
      }}
    >
      {children}
    </ConfirmButton>
  );
}
