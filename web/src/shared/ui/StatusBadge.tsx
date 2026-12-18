export type BadgeTone = 'neutral' | 'success' | 'warning' | 'danger' | 'info';

/**
 * A status. Show the API's label (statusLabel), already in the user's language; choose the tone from the code
 * (status), never from the label.
 */
export function StatusBadge({ label, tone = 'neutral' }: { label: string; tone?: BadgeTone }) {
  return <span className={`ui-badge ui-badge--${tone}`}>{label}</span>;
}
