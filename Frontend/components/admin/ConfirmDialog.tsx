"use client";

import { useEffect, useId, useRef, useState } from "react";
import type { FormEvent } from "react";
import { inputClass, labelClass } from "@/components/events/create/formStyles";

type ReasonInput =
  | { kind: "text"; label: string }
  | {
      kind: "choice";
      label: string;
      options: readonly { value: string; label: string }[];
      noteFor?: string;
      noteLabel?: string;
    };

type ConfirmDialogProps = {
  title: string;
  description: string;
  confirmLabel: string;
  pendingLabel: string;
  reason?: ReasonInput;
  requiredName?: string;
  onClose: () => void;
  onConfirm: (details: { choice: string; text: string }) => Promise<void>;
};

export function ConfirmDialog({
  title,
  description,
  confirmLabel,
  pendingLabel,
  reason,
  requiredName,
  onClose,
  onConfirm,
}: ConfirmDialogProps) {
  const id = useId();
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [choice, setChoice] = useState("");
  const [text, setText] = useState("");
  const [name, setName] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const normalizedName = requiredName?.replace(/\r\n?/g, "\n");
  const multilineName = normalizedName?.includes("\n") ?? false;
  const needsText = reason?.kind === "text" ||
    (reason?.kind === "choice" && reason.noteFor !== undefined && choice === reason.noteFor);
  const valid = (reason?.kind !== "choice" || choice !== "") &&
    (!needsText || text.trim() !== "") &&
    (normalizedName === undefined || name === normalizedName);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    const opener = document.activeElement;
    dialog.showModal();
    return () => {
      dialog.close();
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus();
    };
  }, []);

  async function confirm(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!valid || busy) return;
    setBusy(true);
    setError("");
    try {
      await onConfirm({ choice, text: needsText ? text.trim() : "" });
      onClose();
    } catch (error) {
      setError(error instanceof Error ? error.message : "The action failed. Try again.");
      setBusy(false);
    }
  }

  return (
    <dialog
      ref={dialogRef}
      aria-labelledby={`${id}-title`}
      aria-describedby={`${id}-description`}
      className="fixed inset-0 m-auto max-h-[calc(100%_-_2rem)] w-[calc(100%_-_2rem)] max-w-md overflow-y-auto rounded-lg border border-white/15 bg-surface-high p-6 text-on-surface backdrop:bg-black/70"
      onCancel={(event) => {
        event.preventDefault();
        if (!busy) onClose();
      }}
    >
      <h2 id={`${id}-title`} className="text-xl font-semibold text-primary">{title}</h2>
      <p id={`${id}-description`} className="mt-2 text-sm text-on-surface-variant">{description}</p>
      <form onSubmit={confirm} className="mt-5 grid gap-4">
        {reason?.kind === "choice" && (
          <div>
            <label htmlFor={`${id}-choice`} className={labelClass}>{reason.label}</label>
            <select
              id={`${id}-choice`}
              className={`${inputClass(false)} [color-scheme:dark]`}
              value={choice}
              onChange={(event) => setChoice(event.target.value)}
              required
              disabled={busy}
            >
              <option value="">Select a reason</option>
              {reason.options.map((option) => (
                <option key={option.value} value={option.value}>{option.label}</option>
              ))}
            </select>
          </div>
        )}
        {needsText && reason && (
          <div>
            <label htmlFor={`${id}-text`} className={labelClass}>
              {reason.kind === "text" ? reason.label : reason.noteLabel ?? "Explain the reason"}
            </label>
            <textarea
              id={`${id}-text`}
              className={inputClass(false)}
              rows={3}
              value={text}
              onChange={(event) => setText(event.target.value)}
              required
              disabled={busy}
            />
          </div>
        )}
        {requiredName !== undefined && (
          <div>
            <label htmlFor={`${id}-name`} className="mb-2 block text-sm text-on-surface-variant">
              Type <strong className="whitespace-pre-wrap break-words text-on-surface">{normalizedName}</strong> to confirm
            </label>
            {multilineName ? (
              <textarea
                id={`${id}-name`}
                className={inputClass(false)}
                rows={3}
                value={name}
                onChange={(event) => setName(event.target.value)}
                required
                disabled={busy}
              />
            ) : (
              <input
                id={`${id}-name`}
                className={inputClass(false)}
                autoComplete="off"
                value={name}
                onChange={(event) => setName(event.target.value)}
                required
                disabled={busy}
              />
            )}
          </div>
        )}
        {error && <p role="alert" className="text-sm text-error">{error}</p>}
        <div className="flex flex-wrap justify-end gap-3">
          <button
            type="button"
            aria-disabled={busy}
            onClick={() => { if (!busy) onClose(); }}
            className="rounded border border-white/15 px-4 py-2 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo aria-disabled:opacity-50"
          >
            Cancel
          </button>
          <button
            type="submit"
            aria-disabled={!valid || busy}
            className="rounded bg-primary px-4 py-2 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo aria-disabled:opacity-50"
          >
            {busy ? pendingLabel : confirmLabel}
          </button>
        </div>
      </form>
    </dialog>
  );
}
