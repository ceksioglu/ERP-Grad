import {
  useEffect,
  useEffectEvent,
  useId,
  useState,
  type InputHTMLAttributes,
  type ReactNode,
  type SelectHTMLAttributes,
} from 'react';
import { useTranslation } from 'react-i18next';

interface FieldBase {
  label: ReactNode;
  /** The API's message for this field (Save.fieldErrors), or your own check's. */
  error?: string;
  hint?: ReactNode;
  /** Marks the label "optional"; fields are required unless they say so. */
  optional?: boolean;
}

/** A label, the control, a hint and the error, wired together for screen readers. */
function Field({
  label,
  error,
  hint,
  optional,
  children,
}: FieldBase & { children: (ids: { id: string; describedBy?: string }) => ReactNode }) {
  const { t } = useTranslation();
  const id = useId();
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined;
  return (
    <div className="ui-field">
      <label className="ui-field__label" htmlFor={id}>
        {label}
        {optional && <span className="ui-field__optional"> ({t('shared:fields.optional')})</span>}
      </label>
      {children({ id, describedBy })}
      {hint && (
        <span id={hintId} className="ui-field__hint">
          {hint}
        </span>
      )}
      {error && (
        <span id={errorId} className="ui-field__error">
          {error}
        </span>
      )}
    </div>
  );
}

type InputProps = Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'id'> & FieldBase;

export function TextField({ label, error, hint, optional, ...input }: InputProps) {
  return (
    <Field label={label} error={error} hint={hint} optional={optional}>
      {({ id, describedBy }) => (
        <input
          {...input}
          id={id}
          type="text"
          className="ui-input"
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
        />
      )}
    </Field>
  );
}

/** A password: never kept anywhere but in the form. */
export function PasswordField({ label, error, hint, optional, ...input }: InputProps) {
  return (
    <Field label={label} error={error} hint={hint} optional={optional}>
      {({ id, describedBy }) => (
        <input
          {...input}
          id={id}
          type="password"
          className="ui-input"
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
        />
      )}
    </Field>
  );
}

/**
 * A search box for a list's filters: it searches as you type, a moment after the last key, so the list isn't asked
 * again for every letter. `value` is the search in force (from useListParams); `onSearch` gets the new one, trimmed.
 * When `value` changes from outside, such as Back in the browser, the box shows it.
 *
 *   <SearchField label={t('core:items.search')} value={list.filters.search}
 *     onSearch={(search) => list.setFilter('search', search)} />
 */
export function SearchField({
  label,
  hint,
  value,
  onSearch,
  delay = 300,
  ...input
}: Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'id' | 'value' | 'onChange' | 'defaultValue'> & {
  label: ReactNode;
  hint?: ReactNode;
  value: string;
  onSearch: (search: string) => void;
  /** Milliseconds after the last key. */
  delay?: number;
}) {
  const [text, setText] = useState(value);
  // The search this box last asked for, and the value last seen: a value that isn't our own answer came from outside.
  const [asked, setAsked] = useState(value);
  const [seen, setSeen] = useState(value);
  if (value !== seen) {
    setSeen(value);
    if (value !== asked) {
      setAsked(value);
      setText(value);
    }
  }

  const search = useEffectEvent((wanted: string) => {
    setAsked(wanted);
    onSearch(wanted);
  });
  const wanted = text.trim();
  useEffect(() => {
    if (wanted === value) return;
    const timer = setTimeout(() => search(wanted), delay);
    return () => clearTimeout(timer);
  }, [wanted, value, delay]);

  return (
    <Field label={label} hint={hint}>
      {({ id, describedBy }) => (
        <input
          {...input}
          id={id}
          type="search"
          className="ui-input"
          value={text}
          onChange={(event) => setText(event.target.value)}
          aria-describedby={describedBy}
        />
      )}
    </Field>
  );
}

/**
 * A number typed as text, so "12,5" works in Turkish: read it with parseDecimal from shared/format. Keep the value as
 * a string in the form's state.
 */
export function NumberField({ label, error, hint, optional, ...input }: InputProps) {
  return (
    <Field label={label} error={error} hint={hint} optional={optional}>
      {({ id, describedBy }) => (
        <input
          {...input}
          id={id}
          type="text"
          inputMode="decimal"
          className="ui-input"
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
        />
      )}
    </Field>
  );
}

/** A day, as the API wants it: YYYY-MM-DD. */
export function DateField({ label, error, hint, optional, ...input }: InputProps) {
  return (
    <Field label={label} error={error} hint={hint} optional={optional}>
      {({ id, describedBy }) => (
        <input
          {...input}
          id={id}
          type="date"
          className="ui-input"
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
        />
      )}
    </Field>
  );
}

export interface SelectOption {
  value: string;
  label: string;
}

/** A choice from a list. `placeholder` adds an empty first option, such as "Choose…" or "All". */
export function SelectField({
  label,
  error,
  hint,
  optional,
  options,
  placeholder,
  ...select
}: Omit<SelectHTMLAttributes<HTMLSelectElement>, 'id'> &
  FieldBase & { options: readonly SelectOption[]; placeholder?: string }) {
  return (
    <Field label={label} error={error} hint={hint} optional={optional}>
      {({ id, describedBy }) => (
        <select
          {...select}
          id={id}
          className="ui-input"
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
        >
          {placeholder !== undefined && <option value="">{placeholder}</option>}
          {options.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      )}
    </Field>
  );
}

/**
 * Checkboxes that belong together under one label, with one hint and one error for the group, such as "at least one
 * of these". It takes a whole row of a form.
 */
export function CheckboxGroup({ label, error, hint, children }: Omit<FieldBase, 'optional'> & { children: ReactNode }) {
  const id = useId();
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  return (
    <fieldset className="ui-choices" aria-describedby={[hintId, errorId].filter(Boolean).join(' ') || undefined}>
      <legend className="ui-field__label">{label}</legend>
      <div className="ui-choices__options">{children}</div>
      {hint && (
        <span id={hintId} className="ui-field__hint">
          {hint}
        </span>
      )}
      {error && (
        <span id={errorId} className="ui-field__error">
          {error}
        </span>
      )}
    </fieldset>
  );
}

export function CheckboxField({
  label,
  ...input
}: Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'id'> & { label: ReactNode }) {
  const id = useId();
  return (
    <div className="ui-checkbox">
      <input {...input} id={id} type="checkbox" />
      <label htmlFor={id}>{label}</label>
    </div>
  );
}
