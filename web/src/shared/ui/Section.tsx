import { useId, type ReactNode } from 'react';

/** A titled part of a page, in a card: a record's lines, its totals, a report's table. Actions go on the right. */
export function Section({
  title,
  description,
  actions,
  children,
}: {
  title: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
  children: ReactNode;
}) {
  const titleId = useId();
  return (
    <section className="ui-card ui-stack" aria-labelledby={titleId}>
      <header className="ui-section__header">
        <div>
          <h2 id={titleId}>{title}</h2>
          {description && <p>{description}</p>}
        </div>
        {actions && <div className="ui-row">{actions}</div>}
      </header>
      {children}
    </section>
  );
}
