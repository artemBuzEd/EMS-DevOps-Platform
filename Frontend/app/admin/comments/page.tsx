"use client";

import type { FormEvent } from "react";
import { Suspense, useContext, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { ConfirmDialog } from "@/components/admin/ConfirmDialog";
import { ReviewCountRefresh } from "@/components/admin/reviewCount";
import { StarRating } from "@/components/StarRating";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import {
  ApiError,
  approveComments,
  getAdminComments,
  rejectComment,
  releaseComments,
  restoreComment,
  retryComments,
} from "@/lib/api";
import { formatShortDate, shortUserLabel } from "@/lib/format";
import type {
  AdminComment,
  CommentModerationResult,
  CommentStatus,
  CommentVersion,
  PagedResult,
} from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PATH = "/admin/comments";
// The URL uses the same names as the API's query parameters.
const FILTERS = ["search", "eventId", "authorId", "status", "rating", "from", "to"] as const;

const rejectReasons = [
  { value: "spam", label: "Spam" },
  { value: "toxic", label: "Toxic" },
  { value: "harassment", label: "Harassment" },
  { value: "hate", label: "Hate speech" },
  { value: "off-topic", label: "Off-topic" },
  { value: "other", label: "Other" },
];

const statusLabels: Record<CommentStatus, string> = {
  Published: "Published",
  Pending: "Pending",
  InReview: "In Review",
  Rejected: "Rejected",
};

const secondaryButton =
  "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";
const checkboxClass =
  "size-4 rounded accent-indigo [color-scheme:dark] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-indigo disabled:opacity-50";
const textLink =
  "rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";

type Filter = (typeof FILTERS)[number];
type Rejection =
  | { kind: "single"; item: CommentVersion }
  | { kind: "bulk"; items: CommentVersion[]; queryString: string };
type Action = "Approve" | "Reject" | "Restore" | "Retry" | "Release";
type Running = { action: Exclude<Action, "Reject">; ids: number[] };

const resultMessages: Record<Action, { changed: string; skipped: string }> = {
  Approve: { changed: "Comment approved.", skipped: "This comment is no longer In Review." },
  Reject: { changed: "Comment rejected.", skipped: "This comment can no longer be rejected." },
  Restore: { changed: "Comment restored.", skipped: "This comment is already published." },
  Retry: { changed: "Comment sent to the model again.", skipped: "This comment is no longer Pending." },
  Release: { changed: "Comment released.", skipped: "This comment is no longer Pending." },
};

function versionOf({ id, version }: AdminComment): CommentVersion {
  return { id, version };
}

function staleMessage(count: number): string {
  return count === 1
    ? "1 comment was edited since you loaded this page; review it again."
    : `${count} comments were edited since you loaded this page; review them again.`;
}

function canReject({ status }: AdminComment): boolean {
  return status === "Published" || status === "InReview";
}

function isPending({ status }: AdminComment): boolean {
  return status === "Pending";
}

// rows that at least one bulk action applies to
function canSelect(comment: AdminComment): boolean {
  return canReject(comment) || isPending(comment);
}

function releaseWarning(count: number): string {
  return count === 1
    ? "Release this comment? It will be published without a toxicity score."
    : `Release ${count} comments? They will be published without a toxicity score.`;
}

function hrefFor(query: URLSearchParams): string {
  const qs = query.toString();
  return qs ? `${PATH}?${qs}` : PATH;
}

export default function AdminCommentsPage() {
  return (
    <section aria-labelledby="comments-heading">
      <h1 id="comments-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">
        Comments
      </h1>
      {/* useSearchParams requires a Suspense boundary. */}
      <Suspense fallback={<Loading />}>
        <Comments />
      </Suspense>
    </section>
  );
}

function Loading() {
  return <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading comments…</p>;
}

function Comments() {
  const searchParams = useSearchParams();
  const [rejection, setRejection] = useState<Rejection | null>(null);
  const [running, setRunning] = useState<Running | null>(null);
  const refreshReviewCount = useContext(ReviewCountRefresh);
  const [feedback, setFeedback] = useState<{ text: string; error?: boolean }>();
  const feedbackRef = useRef<HTMLParagraphElement>(null);
  const requestVersion = useRef(0);

  useEffect(() => {
    if (feedback && rejection === null && running === null) feedbackRef.current?.focus();
  }, [feedback, rejection, running]);

  const query = new URLSearchParams();
  for (const key of FILTERS) {
    const value = searchParams.get(key);
    if (value) query.set(key, value);
  }
  const filtered = query.toString() !== "";
  const sort = searchParams.get("sort");
  if (sort) query.set("sort", sort);
  const filterKey = query.toString();
  const page = searchParams.get("page");
  if (page) query.set("page", page);
  const queryString = query.toString();

  if (rejection?.kind === "bulk" && rejection.queryString !== queryString) setRejection(null);

  const comments = useResource(async (signal) => {
    const version = ++requestVersion.current;
    const page = await getAdminComments(queryString, signal);
    return { queryString, page, version };
  }, [queryString]);
  const staleResults = comments.status === "ready" && comments.data.queryString !== queryString;
  const bulkCount = rejection?.kind === "bulk" ? rejection.items.length : 0;

  /** The current view narrowed by one more filter, starting from its first page. */
  function filterHref(key: Filter, value: string): string {
    const next = new URLSearchParams(filterKey);
    next.set(key, value);
    return hrefFor(next);
  }

  function pageHref(target: number): string {
    const next = new URLSearchParams(filterKey);
    if (target > 1) next.set("page", String(target));
    return hrefFor(next);
  }

  function reload() {
    comments.retry();
    refreshReviewCount();
  }

  function showResult(result: CommentModerationResult, action: Action) {
    if (result.changed.length) {
      setFeedback({ text: resultMessages[action].changed });
    } else if (result.stale.length) {
      setFeedback({ text: staleMessage(result.stale.length) });
    } else if (result.skipped.length) {
      setFeedback({ text: resultMessages[action].skipped });
    } else {
      setFeedback({ text: "This comment no longer exists." });
    }
    reload();
  }

  function showCounts({ changed, skipped, notFound, stale }: CommentModerationResult) {
    const counts = `Changed ${changed.length}, skipped ${skipped.length}, not found ${notFound.length}.`;
    setFeedback({ text: stale.length ? `${counts} ${staleMessage(stale.length)}` : counts });
    reload();
  }

  function errorMessage(error: unknown, action: Action, bulk = false) {
    if (error instanceof ApiError && error.status === 403) return "You’re not authorized to moderate comments.";
    if (error instanceof ApiError && error.status === 400 && action === "Reject") {
      return "Check the reason and try again.";
    }
    return `Couldn’t ${action.toLowerCase()} ${bulk ? "the selected comments" : "this comment"}. Try again.`;
  }

  async function reject(selection: Rejection, choice: string, note: string) {
    try {
      if (selection.kind === "single") {
        showResult(await rejectComment([selection.item], choice, note), "Reject");
      } else {
        showCounts(await rejectComment(selection.items, choice, note));
      }
    } catch (error) {
      throw new Error(errorMessage(error, "Reject", selection.kind === "bulk"));
    }
  }

  async function run(
    { action, ids }: Running,
    question: string,
    bulk: boolean,
    send: () => Promise<CommentModerationResult>,
  ) {
    if (!window.confirm(question)) return;
    setRunning({ action, ids });
    setFeedback(undefined);
    try {
      const result = await send();
      if (bulk) showCounts(result);
      else showResult(result, action);
    } catch (error) {
      setFeedback({ text: errorMessage(error, action, bulk), error: true });
    } finally {
      setRunning(null);
    }
  }

  return (
    <>
      {/* Remounting on a filter change keeps the fields in step with back/forward and row links. */}
      <Filters key={filterKey} values={searchParams} />

      {feedback && (
        <p
          ref={feedbackRef}
          role={feedback.error ? "alert" : "status"}
          tabIndex={-1}
          className={`mt-4 text-sm ${feedback.error ? "text-error" : "text-on-surface"}`}
        >
          {feedback.text}
        </p>
      )}

      {(comments.status === "loading" || staleResults) && <Loading />}

      {comments.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {comments.error instanceof ApiError && comments.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : comments.error instanceof ApiError && comments.error.status === 400 ? (
            <>
              <p className="mb-4 text-sm text-error">These filters aren’t valid.</p>
              <Link href={PATH} className={secondaryButton}>Clear filters</Link>
            </>
          ) : (
            <>
              <p className="mb-4 text-sm text-error">Couldn’t load comments.</p>
              <button type="button" onClick={comments.retry} className={secondaryButton}>Retry</button>
            </>
          )}
        </div>
      )}

      {comments.status === "ready" && !staleResults && (
        <Results
          key={comments.data.version}
          data={comments.data.page}
          filtered={filtered}
          filterHref={filterHref}
          pageHref={pageHref}
          running={running}
          onReject={(item) => {
            setFeedback(undefined);
            setRejection({ kind: "single", item });
          }}
          onRejectSelected={(items) => {
            setFeedback(undefined);
            setRejection({ kind: "bulk", items, queryString });
          }}
          onApprove={(item) => run(
            { action: "Approve", ids: [item.id] },
            "Approve this comment? It will be visible to everyone.",
            false,
            () => approveComments([item]),
          )}
          onApproveSelected={(items) => run(
            { action: "Approve", ids: items.map((item) => item.id) },
            `Approve ${items.length} ${items.length === 1 ? "comment? It" : "comments? They"} will be visible to everyone.`,
            true,
            () => approveComments(items),
          )}
          onRestore={(item) => run(
            { action: "Restore", ids: [item.id] },
            "Restore this comment? It will be visible to everyone again.",
            false,
            () => restoreComment(item),
          )}
          onRetry={(item) => run(
            { action: "Retry", ids: [item.id] },
            "Send this comment to the model again?",
            false,
            () => retryComments([item.id]),
          )}
          onRetrySelected={(items) => run(
            { action: "Retry", ids: items.map((item) => item.id) },
            `Send ${items.length} ${items.length === 1 ? "comment" : "comments"} to the model again?`,
            true,
            () => retryComments(items.map((item) => item.id)),
          )}
          onRelease={(item) => run(
            { action: "Release", ids: [item.id] },
            releaseWarning(1),
            false,
            () => releaseComments([item]),
          )}
          onReleaseSelected={(items) => run(
            { action: "Release", ids: items.map((item) => item.id) },
            releaseWarning(items.length),
            true,
            () => releaseComments(items),
          )}
        />
      )}

      {rejection !== null && (
        <ConfirmDialog
          title={bulkCount ? "Reject selected comments" : "Reject comment"}
          description={bulkCount
            ? `${bulkCount} ${bulkCount === 1 ? "comment" : "comments"} will be rejected and hidden from public view.`
            : "The comment will be hidden from public view. You can restore it later."}
          confirmLabel={bulkCount ? "Reject selected" : "Reject comment"}
          pendingLabel="Rejecting…"
          reason={{
            kind: "choice",
            label: "Reason",
            options: rejectReasons,
            noteFor: "other",
            noteLabel: "Explain the other reason",
          }}
          onClose={() => setRejection((current) => current === rejection ? null : current)}
          onConfirm={({ choice, text }) => reject(rejection, choice, text)}
        />
      )}
    </>
  );
}

function Results({
  data: { items, totalCount, page, pageSize },
  filtered,
  filterHref,
  pageHref,
  running,
  onReject,
  onRejectSelected,
  onApprove,
  onApproveSelected,
  onRestore,
  onRetry,
  onRetrySelected,
  onRelease,
  onReleaseSelected,
}: {
  data: PagedResult<AdminComment>;
  filtered: boolean;
  filterHref: (key: Filter, value: string) => string;
  pageHref: (target: number) => string;
  running: Running | null;
  onReject: (item: CommentVersion) => void;
  onRejectSelected: (items: CommentVersion[]) => void;
  onApprove: (item: CommentVersion) => void;
  onApproveSelected: (items: CommentVersion[]) => void;
  onRestore: (item: CommentVersion) => void;
  onRetry: (item: CommentVersion) => void;
  onRetrySelected: (items: CommentVersion[]) => void;
  onRelease: (item: CommentVersion) => void;
  onReleaseSelected: (items: CommentVersion[]) => void;
}) {
  const [selectedIds, setSelectedIds] = useState<number[]>([]);

  if (totalCount === 0) {
    return (
      <p role="status" className="mt-6 text-sm text-on-surface-variant">
        {filtered ? "No comments match these filters." : "No comments yet."}
      </p>
    );
  }

  const totalPages = Math.ceil(totalCount / pageSize);
  const selectableIds = items.filter(canSelect).map((comment) => comment.id);
  const allSelected = selectableIds.length > 0 && selectedIds.length === selectableIds.length;
  const selected = items.filter((comment) => selectedIds.includes(comment.id));
  const approvable = selected.filter((comment) => comment.status === "InReview").map(versionOf);
  const rejectable = selected.filter(canReject).map(versionOf);
  const pending = selected.filter(isPending).map(versionOf);

  return (
    <>
      <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">
        {totalCount.toLocaleString()} {totalCount === 1 ? "comment" : "comments"}
      </p>
      {items.length === 0 ? (
        <p className="mt-4 text-sm text-on-surface-variant">
          There’s nothing on this page. <Link href={pageHref(1)} className={textLink}>Go to the first page</Link>
        </p>
      ) : (
        <>
          <div className="mt-3 flex flex-wrap items-center justify-between gap-3 pl-6">
            <label className="flex min-h-8 items-center gap-2 text-sm text-on-surface-variant">
              <input
                ref={(input) => {
                  if (input) input.indeterminate = selectedIds.length > 0 && !allSelected;
                }}
                type="checkbox"
                className={checkboxClass}
                checked={allSelected}
                disabled={selectableIds.length === 0}
                onChange={(event) => setSelectedIds(event.target.checked ? selectableIds : [])}
              />
              Select all Published, In Review and Pending comments on this page
            </label>
            <div className="flex flex-wrap gap-3">
              <button
                type="button"
                disabled={approvable.length === 0 || running !== null}
                onClick={() => onApproveSelected(approvable)}
                className={`${secondaryButton} disabled:pointer-events-none disabled:opacity-50`}
              >
                Approve selected
              </button>
              <button
                type="button"
                disabled={pending.length === 0 || running !== null}
                onClick={() => onRetrySelected(pending)}
                className={`${secondaryButton} disabled:pointer-events-none disabled:opacity-50`}
              >
                Retry selected
              </button>
              <button
                type="button"
                disabled={pending.length === 0 || running !== null}
                onClick={() => onReleaseSelected(pending)}
                className={`${secondaryButton} disabled:pointer-events-none disabled:opacity-50`}
              >
                Release selected
              </button>
              <button
                type="button"
                disabled={rejectable.length === 0 || running !== null}
                onClick={() => onRejectSelected(rejectable)}
                className={`${secondaryButton} text-error disabled:pointer-events-none disabled:opacity-50`}
              >
                Reject selected
              </button>
            </div>
          </div>
          <ul className="mt-3 grid gap-3">
            {items.map((comment) => (
              <CommentRow
                key={comment.id}
                comment={comment}
                filterHref={filterHref}
                running={running}
                selected={selectedIds.includes(comment.id)}
                onSelectionChange={(checked) => setSelectedIds((ids) => checked
                  ? [...ids, comment.id]
                  : ids.filter((id) => id !== comment.id))}
                onReject={onReject}
                onApprove={onApprove}
                onRestore={onRestore}
                onRetry={onRetry}
                onRelease={onRelease}
              />
            ))}
          </ul>
          <nav aria-label="Comment pages" className="mt-6 flex flex-wrap items-center justify-between gap-3">
            {page > 1 ? (
              <Link href={pageHref(page - 1)} className={secondaryButton}>Previous</Link>
            ) : (
              <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Previous</span>
            )}
            <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
            {page < totalPages ? (
              <Link href={pageHref(page + 1)} className={secondaryButton}>Next</Link>
            ) : (
              <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Next</span>
            )}
          </nav>
        </>
      )}
    </>
  );
}

function Filters({ values }: { values: { get(name: string): string | null } }) {
  const router = useRouter();

  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const next = new URLSearchParams();
    for (const key of FILTERS) {
      const value = String(form.get(key) ?? "").trim();
      if (value) next.set(key, value);
    }
    // oldest first belongs to the status it was opened with
    if (values.get("sort") === "oldest" && next.get("status") === values.get("status")) next.set("sort", "oldest");
    router.push(hrefFor(next));
  }

  function field(name: Filter, label: string, type: "search" | "text" | "date") {
    return (
      <div className="min-w-0">
        <label htmlFor={`filter-${name}`} className={labelClass}>{label}</label>
        <input
          id={`filter-${name}`}
          name={name}
          type={type}
          defaultValue={values.get(name) ?? ""}
          className={`${inputClass(false)} [color-scheme:dark]`}
        />
      </div>
    );
  }

  return (
    <form onSubmit={apply} role="search" aria-label="Filter comments" className="mt-6">
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
        {field("search", "Comment text", "search")}
        {field("eventId", "Event ID", "text")}
        {field("authorId", "Author ID", "text")}
        <div className="min-w-0">
          <label htmlFor="filter-status" className={labelClass}>Status</label>
          <select
            id="filter-status"
            name="status"
            defaultValue={values.get("status") ?? ""}
            className={`${inputClass(false)} [color-scheme:dark]`}
          >
            <option value="">Any status</option>
            {Object.entries(statusLabels).map(([value, label]) => (
              <option key={value} value={value}>{label}</option>
            ))}
          </select>
        </div>
        <div className="min-w-0">
          <label htmlFor="filter-rating" className={labelClass}>Rating</label>
          <select
            id="filter-rating"
            name="rating"
            defaultValue={values.get("rating") ?? ""}
            className={`${inputClass(false)} [color-scheme:dark]`}
          >
            <option value="">Any rating</option>
            {[5, 4, 3, 2, 1, 0].map((rating) => (
              <option key={rating} value={rating}>
                {rating} {rating === 1 ? "star" : "stars"}
              </option>
            ))}
          </select>
        </div>
        {field("from", "From date", "date")}
        {field("to", "To date", "date")}
      </div>
      <div className="mt-4 flex flex-wrap gap-3">
        <button
          type="submit"
          className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo"
        >
          Apply filters
        </button>
        <Link href={PATH} onClick={(event) => event.currentTarget.closest("form")?.reset()} className={secondaryButton}>
          Clear
        </Link>
      </div>
    </form>
  );
}

function CommentRow({
  comment,
  filterHref,
  running,
  selected,
  onSelectionChange,
  onReject,
  onApprove,
  onRestore,
  onRetry,
  onRelease,
}: {
  comment: AdminComment;
  filterHref: (key: Filter, value: string) => string;
  running: Running | null;
  selected: boolean;
  onSelectionChange: (checked: boolean) => void;
  onReject: (item: CommentVersion) => void;
  onApprove: (item: CommentVersion) => void;
  onRestore: (item: CommentVersion) => void;
  onRetry: (item: CommentVersion) => void;
  onRelease: (item: CommentVersion) => void;
}) {
  const author =
    `${comment.authorFirstName} ${comment.authorLastName}`.trim() || shortUserLabel(comment.authorId);
  const event =
    comment.eventState === "Found"
      ? comment.eventTitle
      : comment.eventState === "Deleted"
        ? "Deleted event"
        : "Event title unavailable";
  const reason = rejectReasons.find(({ value }) => value === comment.reasonCode)?.label ?? comment.reasonCode;
  const runningHere = running?.ids.includes(comment.id) ? running.action : null;

  return (
    <li className="grid min-w-0 grid-cols-[auto_minmax(0,1fr)] gap-4 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-5 sm:grid-cols-[auto_minmax(0,1fr)_7.5rem] sm:gap-y-6">
      <label className="flex size-6 items-center justify-center">
        <input
          type="checkbox"
          aria-label={`Select comment ${comment.id} by ${author}`}
          className={checkboxClass}
          checked={selected}
          disabled={!canSelect(comment)}
          onChange={(event) => onSelectionChange(event.target.checked)}
        />
      </label>
      <div className="min-w-0">
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
          <Link
            href={filterHref("authorId", comment.authorId)}
            title="Show this author’s comments"
            className={`${textLink} min-w-0 break-words text-sm font-medium text-primary`}
          >
            {author}
          </Link>
          <StarRating rating={comment.rating} />
        </div>
        {/* Comment text is untrusted: render it as a text child only, never as HTML. */}
        <p className="mt-3 text-sm whitespace-pre-wrap break-words text-on-surface">{comment.text}</p>
        {comment.status === "InReview" && <ModelVerdict comment={comment} />}
        <div className="mt-4 flex flex-wrap justify-between gap-x-4 gap-y-2 text-xs text-on-surface-variant">
          <Link
            href={filterHref("eventId", comment.eventId)}
            title="Show this event’s comments"
            className={`${textLink} min-w-0 break-words ${comment.eventState === "Found" ? "" : "text-muted italic"}`}
          >
            {event}
          </Link>
          <time dateTime={comment.addedAt.slice(0, 10)} className="font-mono">
            {formatShortDate(comment.addedAt)}
          </time>
        </div>
      </div>
      <div className="col-start-2 flex flex-wrap items-center justify-between gap-3 border-t border-white/10 pt-3 sm:col-start-auto sm:flex-col sm:items-start sm:justify-start sm:border-t-0 sm:border-l sm:pt-0 sm:pl-4">
        <div>
          <span className="block text-xs text-on-surface-variant">Status</span>
          <span className={`text-sm font-medium ${comment.status === "Rejected" ? "text-error" : "text-on-surface"}`}>
            {statusLabels[comment.status] ?? comment.status}
          </span>
          {comment.status === "Rejected" && reason && (
            <span className="mt-1 block text-xs text-on-surface-variant">{reason}</span>
          )}
        </div>
        {comment.status === "InReview" && (
          <button
            type="button"
            onClick={() => onApprove(versionOf(comment))}
            disabled={running !== null}
            className={`${secondaryButton} disabled:opacity-50`}
          >
            {runningHere === "Approve" ? "Approving…" : "Approve"}
          </button>
        )}
        {isPending(comment) && (
          <>
            <button
              type="button"
              onClick={() => onRetry(versionOf(comment))}
              disabled={running !== null}
              className={`${secondaryButton} disabled:opacity-50`}
            >
              {runningHere === "Retry" ? "Retrying…" : "Retry"}
            </button>
            <button
              type="button"
              onClick={() => onRelease(versionOf(comment))}
              disabled={running !== null}
              className={`${secondaryButton} disabled:opacity-50`}
            >
              {runningHere === "Release" ? "Releasing…" : "Release"}
            </button>
          </>
        )}
        {canReject(comment) && (
          <button
            type="button"
            onClick={() => onReject(versionOf(comment))}
            disabled={running !== null}
            className={`${secondaryButton} text-error disabled:opacity-50`}
          >
            Reject
          </button>
        )}
        {comment.status === "Rejected" && (
          <button
            type="button"
            onClick={() => onRestore(versionOf(comment))}
            disabled={running !== null}
            className={`${secondaryButton} disabled:opacity-50`}
          >
            {runningHere === "Restore" ? "Restoring…" : "Restore"}
          </button>
        )}
      </div>
    </li>
  );
}

function ModelVerdict({ comment }: { comment: AdminComment }) {
  const { modelLabel, toxicityScore, hateProbability, modelVersion } = comment;
  if (modelLabel === null) {
    return <p className="mt-3 text-xs text-muted">Not scored by the model</p>;
  }

  const facts = [
    ["Model label", modelLabel],
    ["Toxicity Score", toxicityScore === null ? "unavailable" : `${(toxicityScore * 100).toFixed(1)}%`],
    ["P(hate)", hateProbability?.toFixed(3) ?? "unavailable"],
    ["Model version", modelVersion ?? "unavailable"],
  ];

  return (
    <dl className="mt-3 flex flex-wrap gap-x-6 gap-y-2 text-xs">
      {facts.map(([term, value]) => (
        <div key={term} className="min-w-0">
          <dt className="text-on-surface-variant">{term}</dt>
          <dd className="font-mono break-words text-on-surface">{value}</dd>
        </div>
      ))}
    </dl>
  );
}
