import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { ConfirmButton } from './Dialog';

describe('ConfirmButton', () => {
  it.each([{ disabled: true }, { busy: true }])('waits in the open dialog too, when it becomes %o', async (state) => {
    const user = userEvent.setup();
    const onConfirm = vi.fn();
    const button = (more = {}) => (
      <ConfirmButton title="Approve it?" message="It becomes final." onConfirm={onConfirm} {...more}>
        Approve
      </ConfirmButton>
    );
    const { rerender } = render(button());
    await user.click(screen.getByRole('button', { name: 'Approve' }));
    const confirm = within(screen.getByRole('dialog')).getByRole('button', { name: 'Approve' });

    rerender(button(state));
    expect(confirm).toBeDisabled();
    await user.click(confirm);
    expect(onConfirm).not.toHaveBeenCalled();

    rerender(button());
    await user.click(confirm);
    expect(onConfirm).toHaveBeenCalledOnce();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
});
