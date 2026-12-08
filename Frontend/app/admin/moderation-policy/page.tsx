"use client";

import { useContext, useEffect, useRef, useState, type FormEvent } from "react";
import { ConfirmDialog } from "@/components/admin/ConfirmDialog";
import { modeEffects, PolicyRefresh } from "@/components/admin/ModeBanner";
import { errorTextClass, helpClass, inputClass, labelClass } from "@/components/events/create/formStyles";
import { ApiError, getModerationPolicy, getModerationPolicyHistory, updateModerationPolicy } from "@/lib/api";
import { useAuth } from "@/lib/auth/useAuth";
import { shortUserLabel } from "@/lib/format";
import type { ModerationMode, ModerationPolicy, ModerationPolicyChange, ModerationPolicySettings, PagedResult } from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PAGE_SIZE = 10;
const modes: ModerationMode[] = ["Normal", "Bypass", "Hold"];
const thresholds = [
  { name: "reviewThreshold", label: "Review threshold", help: "A toxicity score at or above this goes In Review." },
  { name: "rejectThreshold", label: "Reject threshold", help: "At or above this the comment is rejected if auto-reject is on, otherwise it goes In Review." },
  { name: "hateReviewThreshold", label: "Hate review threshold", help: "A hate probability at or above this goes In Review." },
] as const;
type Threshold = (typeof thresholds)[number]["name"];
type Field = Threshold | "mode" | "autoRejectEnabled";
type FieldErrors = Partial<Record<Field, string>>;

const secondaryButton = "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo aria-disabled:opacity-50";
const panel = "rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest";
const dateTime = new Intl.DateTimeFormat("en-US", { dateStyle: "medium", timeStyle: "short" });

function useActorName() {
  const { user } = useAuth();
  return (actorId: string | null) =>
    actorId === null ? "System" : actorId === user?.sub ? "You" : shortUserLabel(actorId);
}

// the same rules as the backend validator
function validate(values: Record<Threshold, number>): FieldErrors {
  const errors: FieldErrors = {};
  for (const { name, label } of thresholds) {
    const value = values[name];
    if (!(value >= 0 && value <= 1)) errors[name] = `The ${label.toLowerCase()} must be between 0 and 1.`;
  }
  const { reviewThreshold, rejectThreshold, hateReviewThreshold } = values;
  if (!errors.reviewThreshold && !errors.rejectThreshold && reviewThreshold >= rejectThreshold) {
    errors.reviewThreshold = "The review threshold must be below the reject threshold.";
  }
  if (!errors.hateReviewThreshold && !errors.reviewThreshold && hateReviewThreshold >= reviewThreshold) {
    errors.hateReviewThreshold = "The hate review threshold must be below the review threshold.";
  }
  return errors;
}

// field names arrive as the C# property names
function serverErrors(errors: Record<string, string[]>): FieldErrors {
  const fields: Field[] = ["mode", "autoRejectEnabled", ...thresholds.map(({ name }) => name)];
  const result: FieldErrors = {};
  for (const [key, messages] of Object.entries(errors)) {
    const field = fields.find((name) => name.toLowerCase() === key.toLowerCase());
    if (field) result[field] = messages[0];
  }
  return result;
}

export default function ModerationPolicyPage() {
  const loaded = useResource(getModerationPolicy, []);
  const refreshBanner = useContext(PolicyRefresh);
  const actorName = useActorName();
  // set once a save or a conflict returns a newer policy
  const [replaced, setReplaced] = useState<ModerationPolicy>();
  const [feedback, setFeedback] = useState<{ text: string; error?: boolean }>();
  const [page, setPage] = useState(1);
  const feedbackRef = useRef<HTMLParagraphElement>(null);
  const policy = replaced ?? (loaded.status === "ready" ? loaded.data : undefined);

  useEffect(() => {
    if (feedback) feedbackRef.current?.focus();
  }, [feedback]);

  function replace(next: ModerationPolicy, saved: boolean) {
    setReplaced(next);
    setPage(1);
    setFeedback(saved
      ? { text: `Saved as version ${next.version}.` }
      : { text: "Someone else changed the policy. It has been reloaded, so check it and save again.", error: true });
    refreshBanner();
  }

  return (
    <section aria-labelledby="policy-heading">
      <h1 id="policy-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">
        Moderation policy
      </h1>
      {feedback && (
        <p ref={feedbackRef} tabIndex={-1} role={feedback.error ? "alert" : "status"} className={`mt-4 text-sm ${feedback.error ? "text-error" : "text-on-surface"}`}>
          {feedback.text}
        </p>
      )}
      {!policy && loaded.status === "loading" && (
        <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading the policy…</p>
      )}
      {!policy && loaded.status === "error" && (
        <div role="alert" className={`mt-6 p-6 ${panel}`}>
          {loaded.error instanceof ApiError && loaded.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : (
            <>
              <p className="mb-4 text-sm text-error">Couldn’t load the policy.</p>
              <button type="button" onClick={loaded.retry} className={secondaryButton}>Retry</button>
            </>
          )}
        </div>
      )}
      {policy && (
        <>
          <p className="mt-4 text-sm text-on-surface-variant">
            Version <span className="font-mono">{policy.version}</span>, last changed by {actorName(policy.updatedBy)} on{" "}
            <time dateTime={policy.updatedAt}>{dateTime.format(new Date(policy.updatedAt))}</time>.
          </p>
          <PolicyForm
            key={policy.version}
            policy={policy}
            onChange={() => setFeedback(undefined)}
            onSaved={(next) => replace(next, true)}
            onConflict={(next) => replace(next, false)}
          />
          <History version={policy.version} page={page} onPage={setPage} />
        </>
      )}
    </section>
  );
}

type PolicyFormProps = {
  policy: ModerationPolicy;
  onChange: () => void;
  onSaved: (policy: ModerationPolicy) => void;
  onConflict: (policy: ModerationPolicy) => void;
};

function PolicyForm({ policy, onChange, onSaved, onConflict }: PolicyFormProps) {
  const [mode, setMode] = useState<ModerationMode>(policy.mode);
  const [values, setValues] = useState<Record<Threshold, string>>({
    reviewThreshold: String(policy.reviewThreshold),
    rejectThreshold: String(policy.rejectThreshold),
    hateReviewThreshold: String(policy.hateReviewThreshold),
  });
  const [autoReject, setAutoReject] = useState(policy.autoRejectEnabled);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [pending, setPending] = useState<ModerationPolicySettings | null>(null);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    onChange();
    const read = (name: Threshold) => (values[name].trim() === "" ? NaN : Number(values[name]));
    const numbers = {
      reviewThreshold: read("reviewThreshold"),
      rejectThreshold: read("rejectThreshold"),
      hateReviewThreshold: read("hateReviewThreshold"),
    };
    const nextErrors = validate(numbers);
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length === 0) {
      setPending({ mode, ...numbers, autoRejectEnabled: autoReject });
    }
  }

  async function save(settings: ModerationPolicySettings, reason: string) {
    try {
      const result = await updateModerationPolicy({ ...settings, version: policy.version, reason });
      (result.saved ? onSaved : onConflict)(result.policy);
    } catch (error) {
      const fieldErrors = error instanceof ApiError && error.fieldErrors ? serverErrors(error.fieldErrors) : {};
      // anything that belongs to no field stays in the dialog
      if (Object.keys(fieldErrors).length === 0) {
        const message = error instanceof ApiError ? Object.values(error.fieldErrors ?? {})[0]?.[0] : undefined;
        throw message ? new Error(message) : error;
      }
      setErrors(fieldErrors);
    }
  }

  // the dialog has its own form so it cannot sit inside this one
  return (
    <>
      <form noValidate onSubmit={submit} className={`mt-6 grid gap-6 p-6 ${panel}`}>
        <div className="max-w-sm">
          <label htmlFor="policy-mode" className={labelClass}>Mode</label>
          <select
            id="policy-mode"
            value={mode}
            onChange={(event) => setMode(event.target.value as ModerationMode)}
            aria-describedby="policy-mode-help"
            className={`${inputClass(!!errors.mode)} [color-scheme:dark]`}
          >
            {modes.map((option) => <option key={option} value={option}>{option}</option>)}
          </select>
          <p id="policy-mode-help" className={helpClass}>{modeEffects[mode]}</p>
          {errors.mode && <p role="alert" className={errorTextClass}>{errors.mode}</p>}
        </div>
        <div className="grid gap-4 sm:grid-cols-3">
          {thresholds.map(({ name, label, help }) => (
            <div key={name} className="min-w-0">
              <label htmlFor={`policy-${name}`} className={labelClass}>{label}</label>
              <input
                id={`policy-${name}`}
                type="number"
                min={0}
                max={1}
                step={0.01}
                value={values[name]}
                onChange={(event) => setValues((current) => ({ ...current, [name]: event.target.value }))}
                aria-invalid={!!errors[name]}
                aria-describedby={`policy-${name}-help`}
                className={`${inputClass(!!errors[name])} [color-scheme:dark]`}
              />
              <p id={`policy-${name}-help`} className={errors[name] ? errorTextClass : helpClass}>{errors[name] ?? help}</p>
            </div>
          ))}
        </div>
        <div>
          <label className="flex items-center gap-3 text-sm text-on-surface">
            <input type="checkbox" checked={autoReject} onChange={(event) => setAutoReject(event.target.checked)} className="size-4 accent-indigo" />
            Auto-reject
          </label>
          {errors.autoRejectEnabled && <p role="alert" className={errorTextClass}>{errors.autoRejectEnabled}</p>}
        </div>
        <div>
          <button type="submit" className="rounded bg-primary px-4 py-2 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">
            Save
          </button>
        </div>
      </form>
      {pending && (
        <SaveDialog settings={pending} onClose={() => setPending(null)} onConfirm={(reason) => save(pending, reason)} />
      )}
    </>
  );
}

function SaveDialog({ settings, onClose, onConfirm }: {
  settings: ModerationPolicySettings;
  onClose: () => void;
  onConfirm: (reason: string) => Promise<void>;
}) {
  const effects = [
    modeEffects[settings.mode],
    settings.autoRejectEnabled
      ? "Comments scoring at or above the reject threshold are rejected automatically, so other readers can’t see them."
      : "No comment is rejected automatically.",
    "Existing comments don’t change.",
  ];
  return (
    <ConfirmDialog
      title="Save moderation policy"
      description={effects.join(" ")}
      confirmLabel="Save policy"
      pendingLabel="Saving…"
      reason={{ kind: "text", label: "Reason" }}
      onClose={onClose}
      onConfirm={({ text }) => onConfirm(text)}
    />
  );
}

function History({ version, page, onPage }: { version: number; page: number; onPage: (page: number) => void }) {
  const actorName = useActorName();
  // the last page stays up while the next loads so the pager keeps focus
  const [shown, setShown] = useState<PagedResult<ModerationPolicyChange>>();
  const history = useResource(async (signal) => {
    const result = await getModerationPolicyHistory(page, PAGE_SIZE, signal);
    if (!signal.aborted) setShown(result);
    return result;
  }, [page, version]);
  const totalPages = shown ? Math.ceil(shown.totalCount / shown.pageSize) : 0;

  return (
    <section aria-labelledby="policy-history-heading" className="mt-16">
      <h2 id="policy-history-heading" className="text-xl font-medium tracking-tight text-primary">History</h2>
      {history.status === "loading" && <p role="status" className={shown ? "sr-only" : "mt-4 text-sm text-on-surface-variant"}>Loading history…</p>}
      {history.status === "error" && (
        <div role="alert" className={`mt-4 p-6 ${panel}`}>
          <p className="mb-4 text-sm text-error">Couldn’t load the history.</p>
          <button type="button" onClick={history.retry} className={secondaryButton}>Retry</button>
        </div>
      )}
      {shown && (
        <>
          <div role="region" aria-label="Policy history" tabIndex={0} className={`mt-3 overflow-x-auto focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo ${panel}`}>
            <table className="w-full min-w-[960px] text-left text-sm">
              <thead className="bg-surface-low text-xs text-on-surface-variant">
                <tr>
                  {["Version", "Changed", "By", "Mode", "Review", "Reject", "Hate review", "Auto-reject", "Reason"].map((heading) => (
                    <th key={heading} scope="col" className="px-3 py-3 font-medium">{heading}</th>
                  ))}
                </tr>
              </thead>
              <tbody className="text-on-surface-variant">
                {shown.items.map((change) => (
                  <tr key={change.version} className="border-t border-white/[0.08] align-top">
                    <th scope="row" className="px-3 py-3 font-mono font-medium text-primary">{change.version}</th>
                    <td className="whitespace-nowrap px-3 py-3"><time dateTime={change.changedAt}>{dateTime.format(new Date(change.changedAt))}</time></td>
                    <td className="whitespace-nowrap px-3 py-3">{actorName(change.changedBy)}</td>
                    <td className="px-3 py-3">{change.mode}</td>
                    <td className="px-3 py-3 tabular-nums">{change.reviewThreshold}</td>
                    <td className="px-3 py-3 tabular-nums">{change.rejectThreshold}</td>
                    <td className="px-3 py-3 tabular-nums">{change.hateReviewThreshold}</td>
                    <td className="px-3 py-3">{change.autoRejectEnabled ? "On" : "Off"}</td>
                    <td className="min-w-48 break-words px-3 py-3">{change.reason}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {totalPages > 1 && (
            <nav aria-label="History pages" className="mt-4 flex flex-wrap items-center justify-between gap-3">
              <button type="button" aria-disabled={page <= 1} onClick={() => { if (page > 1) onPage(page - 1); }} className={secondaryButton}>Previous</button>
              <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
              <button type="button" aria-disabled={page >= totalPages} onClick={() => { if (page < totalPages) onPage(page + 1); }} className={secondaryButton}>Next</button>
            </nav>
          )}
        </>
      )}
    </section>
  );
}
