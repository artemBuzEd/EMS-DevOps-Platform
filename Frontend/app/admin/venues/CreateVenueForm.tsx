"use client";

import { useEffect, useRef, useState, type FormEvent } from "react";
import { errorTextClass, inputClass, labelClass } from "@/components/events/create/formStyles";
import { ApiError, createVenue } from "@/lib/api";
import { SessionExpiredError } from "@/lib/auth/authedFetch";
import type { CreateVenueRequest, Venue } from "@/lib/types";

type VenueField = keyof CreateVenueRequest;
type FieldErrors = Partial<Record<VenueField, string>>;

export const primaryActionClass = "rounded bg-primary px-4 py-2 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo disabled:opacity-60";
export const secondaryActionClass = "rounded border border-white/15 px-4 py-2 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo disabled:opacity-60";
export const indigoFocusClass = "focus:border-indigo focus:ring-indigo/10";

const textFields = [
  { name: "name", label: "Name", maxLength: 150 },
  { name: "address", label: "Address", maxLength: 200 },
  { name: "city", label: "City", maxLength: 50 },
  { name: "country", label: "Country", maxLength: 50 },
] as const;
const fields = [
  ...textFields,
  { name: "latitude", label: "Latitude (optional)" },
  { name: "longitude", label: "Longitude (optional)" },
  { name: "capacity", label: "Capacity (optional)" },
] as const;
const maxCapacity = 2_147_483_647;

export function CreateVenueForm({ onCreated, onCancel }: {
  onCreated: (venue: Venue) => void;
  onCancel: () => void;
}) {
  const formRef = useRef<HTMLFormElement>(null);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [message, setMessage] = useState("");
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    const firstInvalid = fields.find(({ name }) => errors[name]);
    if (!firstInvalid) return;
    const input = formRef.current?.elements.namedItem(firstInvalid.name);
    if (input instanceof HTMLInputElement) input.focus();
  }, [errors]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving) return;

    const form = event.currentTarget;
    const values = new FormData(form);
    const read = (name: VenueField) => String(values.get(name) ?? "").trim();
    const nextErrors: FieldErrors = {};
    const readCoordinate = (name: "latitude" | "longitude", limit: number) => {
      const input = form.elements.namedItem(name) as HTMLInputElement;
      const value = input.value === "" ? null : input.valueAsNumber;
      if (input.validity.badInput || (value !== null && (!Number.isFinite(value) || Math.abs(value) > limit))) {
        nextErrors[name] = `Enter a ${name} between -${limit} and ${limit}.`;
      }
      return value;
    };
    const capacity = read("capacity");
    const body = {
      name: read("name"),
      address: read("address"),
      city: read("city"),
      country: read("country"),
      latitude: readCoordinate("latitude", 90),
      longitude: readCoordinate("longitude", 180),
      capacity: capacity ? Number(capacity) : null,
    };

    for (const { name, maxLength } of textFields) {
      const value = body[name];
      if (!value) nextErrors[name] = "This field is required.";
      else if ([...value].length > maxLength) nextErrors[name] = `Use at most ${maxLength} characters.`;
      else if (value.includes("\0")) nextErrors[name] = "Remove the null character.";
    }
    if (body.capacity !== null && (!/^\d+$/.test(capacity) || body.capacity < 1 || body.capacity > maxCapacity)) {
      nextErrors.capacity = "Enter a whole number from 1 to 2,147,483,647.";
    }

    setMessage("");
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length) return;

    setSaving(true);
    try {
      const venue = await createVenue(body);
      form.reset();
      onCreated(venue);
    } catch (error) {
      if (error instanceof ApiError && error.status === 400) {
        const serverErrors: FieldErrors = {};
        for (const { name } of fields) {
          const messages = error.fieldErrors?.[name];
          if (Array.isArray(messages) && messages.length) serverErrors[name] = messages.join(" ");
        }
        if (Object.keys(serverErrors).length) {
          setErrors(serverErrors);
          return;
        }
      }

      if (error instanceof SessionExpiredError || (error instanceof ApiError && error.status === 401)) {
        setMessage("Your session has expired. Sign in to create a venue.");
      } else if (error instanceof ApiError && error.status === 403) {
        setMessage("You don’t have permission to create venues.");
      } else {
        setMessage("Couldn’t create the venue. Try again.");
      }
    } finally {
      setSaving(false);
    }
  }

  return (
    <section aria-labelledby="create-venue-heading" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-low p-6 sm:p-8">
      <h2 id="create-venue-heading" className="text-xl font-semibold tracking-tight text-primary">Create venue</h2>
      <form ref={formRef} onSubmit={submit} noValidate className="mt-5">
        <fieldset disabled={saving} className="min-w-0">
          <div className="grid gap-4 md:grid-cols-2">
            {fields.map(({ name, label }) => {
              const id = `create-venue-${name}`;
              const error = errors[name];
              const coordinate = name === "latitude" || name === "longitude";
              return (
                <div key={name} className="min-w-0">
                  <label htmlFor={id} className={labelClass}>{label}</label>
                  <input
                    id={id}
                    name={name}
                    type={coordinate ? "number" : "text"}
                    step={coordinate ? "any" : undefined}
                    inputMode={coordinate ? "decimal" : name === "capacity" ? "numeric" : undefined}
                    required={!coordinate && name !== "capacity"}
                    autoFocus={name === "name"}
                    aria-invalid={error ? true : undefined}
                    aria-describedby={error ? `${id}-error` : undefined}
                    className={inputClass(Boolean(error), indigoFocusClass)}
                  />
                  {error && <p id={`${id}-error`} className={errorTextClass}>{error}</p>}
                </div>
              );
            })}
          </div>
          <div className="mt-5 flex flex-wrap gap-3">
            <button type="submit" className={primaryActionClass}>
              {saving ? "Creating…" : "Create venue"}
            </button>
            <button type="button" onClick={onCancel} className={secondaryActionClass}>
              Cancel
            </button>
          </div>
        </fieldset>
        {message && <p role="alert" className="mt-4 text-sm text-error">{message}</p>}
      </form>
    </section>
  );
}
