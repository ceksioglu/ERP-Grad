import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import type { ClientPathsWithMethod, FetchResponse, MaybeOptionalInit } from 'openapi-fetch';
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, withTimeout } from './client';
import type { paths } from './generated/schema';
import { writesWithoutKey } from './generated/no-key';
import { newKey, pendingSaves, type PendingSave, type SaveRequest, type WriteMethod } from './pending';
import { fieldErrors, toProblem, type Problem } from './problems';
import { useSession } from './session';

type SavePath<M extends WriteMethod> = ClientPathsWithMethod<typeof api, M>;
type ApiInit<M extends WriteMethod, P extends SavePath<M>> = Pick<
  NonNullable<MaybeOptionalInit<paths[P], M>>,
  'params' | 'body'
>;
/**
 * The path, query and body. No headers: useSave adds the Idempotency-Key (the API documents it as a required header
 * on the writes that must have one) and the client adds the language.
 */
type WithoutHeader<Params> = Params extends object ? Omit<Params, 'header'> : Params;
type SaveInit<M extends WriteMethod, P extends SavePath<M>> = {
  [K in keyof ApiInit<M, P>]: K extends 'params' ? WithoutHeader<ApiInit<M, P>[K]> : ApiInit<M, P>[K];
};
type SaveData<M extends WriteMethod, P extends SavePath<M>> =
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- openapi-fetch's own constraint
  paths[P][M] extends infer Operation extends Record<string | number, any>
    ? NonNullable<FetchResponse<Operation, ApiInit<M, P>, 'application/json'>['data']>
    : never;

/** A save as data, with the type of its answer. Build it with `saveRequest`. */
export type TypedSaveRequest<Data> = SaveRequest & { readonly answer?: Data };

/**
 * A typed save request, checked against the API: the path, its parameters and the body.
 *
 *   saveRequest('post', '/api/work-centers/{id}/deactivate', { params: { path: { id } } })
 */
export function saveRequest<M extends WriteMethod, P extends SavePath<M>>(
  method: M,
  path: P,
  init: SaveInit<M, P>,
): TypedSaveRequest<SaveData<M, P>> {
  const { params, body } = init as { params?: SaveRequest['params']; body?: unknown };
  return { method, path, params, body };
}

/**
 * idle: nothing sent yet. saving: waiting for the answer; the form is locked.
 * pending: no clear answer (no answer in 20 s, 408, 5xx, an unreadable success, or the session ended): it may or may
 *   not be saved. The form stays locked with its values; Retry sends the same request with the same key, so it is
 *   never saved twice.
 * refused: the API said no (another 4xx); nothing was saved. The form unlocks and shows the API's message.
 * saved: done. refreshFailed: saved, but the lists didn't reload; Refresh only reads again.
 */
export type SaveStatus = 'idle' | 'saving' | 'pending' | 'refused' | 'saved' | 'refreshFailed';

export interface SaveOptions<Data> {
  /**
   * Names this form or action, so a pending save comes back after a reload: "manufacturing.work-center.12.edit".
   * Use one per form and per action of a record.
   */
  id: string;
  /** Queries to reload after a save: the lists and details the save changed. */
  refresh?: readonly QueryKey[];
  /** Runs with the API's answer, before the reload: navigate to a new record here. */
  onSaved?: (data: Data) => void;
}

export interface Save<Data> {
  status: SaveStatus;
  /** The API's refusal, when status is refused. */
  problem: Problem | null;
  /** The refusal's messages per field, keyed like the request's JSON. */
  fieldErrors: Record<string, string>;
  /** The request waiting for Retry; its body restores the form's values after a reload. */
  pending: SaveRequest | null;
  /** True while saving or pending: keep the form's fields and buttons disabled. */
  locked: boolean;
  save(request: TypedSaveRequest<Data>): Promise<void>;
  retry(): Promise<void>;
  refresh(): Promise<void>;
  /** Back to idle after saved or refused, for another save on the same form. */
  reset(): void;
}

type Outcome =
  | { kind: 'saved'; data: unknown }
  | { kind: 'refused'; problem: Problem }
  | { kind: 'unknown' }
  | { kind: 'sessionEnded' };

async function send({ key, request }: PendingSave): Promise<Outcome> {
  const timeout = withTimeout();
  try {
    const init = {
      params: request.params,
      body: request.body,
      headers: key ? { 'Idempotency-Key': key } : {},
      signal: timeout.signal,
    };
    const { data, error, response } = await api.request(request.method, request.path as never, init as never);
    if (response.ok) return { kind: 'saved', data };
    if (response.status === 401) return { kind: 'sessionEnded' };
    if (response.status === 408 || response.status >= 500) return { kind: 'unknown' };
    return { kind: 'refused', problem: toProblem(response.status, error) };
  } catch {
    return { kind: 'unknown' }; // no answer, too late, or a success we couldn't read
  } finally {
    timeout.done();
  }
}

function keyFor(request: SaveRequest): string | null {
  return writesWithoutKey.has(`${request.method.toUpperCase()} ${request.path}`) ? null : newKey();
}

interface State {
  status: SaveStatus;
  problem: Problem | null;
  pending: PendingSave | null;
}

/**
 * Saves through the API with the rules every screen needs (docs/frontend-guide.md, section 6). Show its state with
 * <SaveBar>, and disable the form while `locked`.
 */
export function useSave<Data = unknown>({ id, refresh = [], onSaved }: SaveOptions<Data>): Save<Data> {
  const { user } = useSession();
  const userId = user?.userId ?? 0;
  const queryClient = useQueryClient();
  const sending = useRef(false);
  const shown = useRef(true);
  useEffect(() => {
    shown.current = true;
    return () => {
      shown.current = false;
    };
  }, []);
  const [state, setState] = useState<State>(() => {
    const pending = pendingSaves.read(userId, id);
    return { status: pending ? 'pending' : 'idle', problem: null, pending };
  });

  const reload = useCallback(async () => {
    await Promise.all(
      refresh.map(async (queryKey) => {
        await queryClient.invalidateQueries({ queryKey, refetchType: 'none' });
        await queryClient.refetchQueries({ queryKey, type: 'active' }, { throwOnError: true });
      }),
    );
  }, [queryClient, refresh]);

  const run = useCallback(
    async (pending: PendingSave) => {
      if (sending.current) return;
      sending.current = true;
      // Kept before sending, so a reload during the save keeps it. Never a request without a key: those carry a
      // password, which must not be stored.
      if (pending.key) pendingSaves.write(userId, id, pending);
      setState({ status: 'saving', problem: null, pending });
      const outcome = await send(pending);
      sending.current = false;

      if (!shown.current) {
        // The form is gone: the user left the page, signed out, or someone else signed in. A late answer only settles
        // what is kept for its own user, and never runs onSaved, which could take the next user somewhere.
        if (outcome.kind === 'saved' || outcome.kind === 'refused') pendingSaves.remove(userId, id);
        return;
      }

      if (outcome.kind === 'unknown' || outcome.kind === 'sessionEnded') {
        // Kept for Retry. When the session ended, the app goes to sign-in, and Retry is back after it.
        setState({ status: 'pending', problem: null, pending });
        return;
      }
      pendingSaves.remove(userId, id);
      if (outcome.kind === 'refused') {
        setState({ status: 'refused', problem: outcome.problem, pending: null });
        return;
      }
      setState({ status: 'saved', problem: null, pending: null });
      onSaved?.(outcome.data as Data);
      try {
        await reload();
      } catch {
        setState({ status: 'refreshFailed', problem: null, pending: null });
      }
    },
    [userId, id, onSaved, reload],
  );

  const save = useCallback(
    (request: TypedSaveRequest<Data>) => run({ key: keyFor(request), request, startedAt: new Date().toISOString() }),
    [run],
  );

  const retry = useCallback(async () => {
    if (state.pending) await run(state.pending);
  }, [run, state.pending]);

  const refreshAgain = useCallback(async () => {
    try {
      await reload();
      setState({ status: 'saved', problem: null, pending: null });
    } catch {
      setState({ status: 'refreshFailed', problem: null, pending: null });
    }
  }, [reload]);

  const reset = useCallback(() => {
    setState((current) =>
      current.status === 'saving' || current.status === 'pending'
        ? current
        : { status: 'idle', problem: null, pending: null },
    );
  }, []);

  return {
    status: state.status,
    problem: state.problem,
    fieldErrors: fieldErrors(state.problem),
    pending: state.pending?.request ?? null,
    locked: state.status === 'saving' || state.status === 'pending',
    save,
    retry,
    refresh: refreshAgain,
    reset,
  };
}
