import type { QueryKey } from '@tanstack/react-query';
import { useSave } from '@/shared/api/saves';

/**
 * The two saves on a master record's page: its fields, and retiring it or bringing it back. Only one goes at a time:
 * while either has no clear answer yet, or the record is being read again, `busy` keeps both from being sent.
 */
export function useRecordSaves(record: string, refresh: QueryKey[], reloading: boolean) {
  const edit = useSave({ id: `core.${record}.edit`, refresh });
  const active = useSave({ id: `core.${record}.active`, refresh });
  return { edit, active, busy: reloading || edit.locked || active.locked };
}
