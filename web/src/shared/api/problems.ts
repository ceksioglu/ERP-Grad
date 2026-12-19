/**
 * An error from the API: a ProblemDetails with a stable English `code` (use it in logic) and a `title` already in the
 * caller's language (show it). Validation errors come per field in `errors`.
 */
export interface Problem {
  /** The HTTP status; 0 when no answer came. */
  status: number;
  code: string;
  /** In the caller's language; empty when the API sent none (show a generic message then). */
  title: string;
  errors: Record<string, string[]>;
}

/** Thrown by reads that fail; queries get it as their error. */
export class ApiError extends Error {
  readonly problem: Problem;

  constructor(problem: Problem) {
    super(`${problem.status} ${problem.code}`);
    this.name = 'ApiError';
    this.problem = problem;
  }
}

/** No answer: the server couldn't be reached, didn't answer in time, or sent something unreadable. */
export const noAnswer: Problem = { status: 0, code: 'no_answer', title: '', errors: {} };

function isErrors(value: unknown): value is Record<string, string[]> {
  return (
    typeof value === 'object' &&
    value !== null &&
    Object.values(value).every((messages) => Array.isArray(messages) && messages.every((m) => typeof m === 'string'))
  );
}

/** Reads an error answer's body, whatever it is. */
export function toProblem(status: number, body: unknown): Problem {
  const value = typeof body === 'object' && body !== null ? (body as Record<string, unknown>) : {};
  return {
    status,
    code: typeof value.code === 'string' ? value.code : 'error',
    title: typeof value.title === 'string' ? value.title : '',
    errors: isErrors(value.errors) ? value.errors : {},
  };
}

/**
 * The first message for each field, keyed like the request's JSON: "workCenterCode", "lines[0].quantity". A malformed
 * value comes as "$.lineNo"; the "$." is dropped.
 */
export function fieldErrors(problem: Problem | null): Record<string, string> {
  const result: Record<string, string> = {};
  for (const [key, messages] of Object.entries(problem?.errors ?? {})) {
    const field = key.startsWith('$.') ? key.slice(2) : key;
    if (messages[0] && !(field in result)) result[field] = messages[0];
  }
  return result;
}
