import type { QueryKey } from '@tanstack/react-query';
import { useState } from 'react';
import { useSave } from '@/shared/api/saves';

/**
 * Saving and removing the lines of a draft: a plan's, a BOM's or a routing's steps. The page holds this, not its lines
 * section, because approving has to wait for it: a draft approved while a line change is still on its way could keep a
 * line that was meant to go. `editing` is the line dialog that's open.
 */
export function useLineSaves<Editing>(ids: { save: string; remove: string }, refresh: readonly QueryKey[]) {
  const [editing, setEditing] = useState<Editing | null>(null);
  const line = useSave({ id: ids.save, refresh, onSaved: () => setEditing(null) });
  const remove = useSave({ id: ids.remove, refresh });
  return { editing, setEditing, line, remove, locked: line.locked || remove.locked };
}

export type LineSaves<Editing> = ReturnType<typeof useLineSaves<Editing>>;
