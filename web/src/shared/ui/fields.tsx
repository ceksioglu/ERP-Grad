import { useId, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes } from 'react';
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
