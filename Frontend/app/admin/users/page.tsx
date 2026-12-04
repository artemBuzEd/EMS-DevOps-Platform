"use client";

import { Suspense, useEffect, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { ConfirmDialog } from "@/components/admin/ConfirmDialog";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import { Chip } from "@/components/primitives";
import { ApiError, getAdminUsers, grantOrganizer, mediaUrl, resyncUser, revokeOrganizer, suspendUser, unsuspendUser } from "@/lib/api";
import { useAuth } from "@/lib/auth/useAuth";
import { formatShortDate, initial, shortUserLabel } from "@/lib/format";
import type { AdminUser, PagedResult } from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PATH = "/admin/users";
const secondaryButton = "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";
const rowButton = `${secondaryButton} aria-disabled:opacity-50`;
const textLink = "rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";

type SuspendedFilter = "" | "true" | "false";
type Filters = { search: string; suspended: SuspendedFilter };
const organizerActions = {
  grant: {
    run: grantOrganizer,
    label: "Grant organizer",
    pending: "Granting…",
    description: (name: string) => `Allow ${name} to create events?`,
    success: (name: string) => `Organizer access granted for ${name}.`,
  },
  revoke: {
    run: revokeOrganizer,
    label: "Revoke organizer",
    pending: "Revoking…",
    description: (name: string) => `Remove organizer access from ${name}?`,
    success: (name: string) => `Organizer access revoked for ${name}.`,
  },
};
type ConfirmedAction = "suspend" | keyof typeof organizerActions;
type RowActions = {
  confirm: (action: ConfirmedAction, user: AdminUser) => void;
  unsuspend: (user: AdminUser) => void;
  resync: (user: AdminUser) => void;
};

function suspendedFilter(value: string | null): SuspendedFilter {
  return value === "true" || value === "false" ? value : "";
}

function queryFor({ search, suspended }: Filters, page: string | null) {
  const query = new URLSearchParams();
  if (search) query.set("search", search);
  if (suspended) query.set("suspended", suspended);
  if (page) query.set("page", page);
  return query.toString();
}

function hrefFor(filters: Filters, page = 1) {
  const query = queryFor(filters, page > 1 ? String(page) : null);
  return query ? `${PATH}?${query}` : PATH;
}

function displayName(user: AdminUser) {
  return `${user.firstName} ${user.lastName}`.trim() || shortUserLabel(user.userId);
}

function Loading() {
  return <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading users…</p>;
}

export default function AdminUsersPage() {
  return (
    <section aria-labelledby="users-heading">
      <h1 id="users-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">Users</h1>
      <Suspense fallback={<Loading />}><Users /></Suspense>
    </section>
  );
}

function Users() {
  const params = useSearchParams();
  const router = useRouter();
  const { user: signedIn } = useAuth();
  const filters: Filters = { search: params.get("search") ?? "", suspended: suspendedFilter(params.get("suspended")) };
  const queryString = queryFor(filters, params.get("page"));
  const users = useResource(async (signal) => ({ queryString, page: await getAdminUsers(queryString, signal) }), [queryString]);
  const stale = users.status === "ready" && users.data.queryString !== queryString;

  const [dialog, setDialog] = useState<{ action: ConfirmedAction; user: AdminUser } | null>(null);
  const organizerAction = dialog && dialog.action !== "suspend" ? organizerActions[dialog.action] : null;
  const [busyId, setBusyId] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<{ text: string; error?: boolean }>();
  const feedbackRef = useRef<HTMLParagraphElement>(null);

  useEffect(() => {
    if (feedback && dialog === null) feedbackRef.current?.focus();
  }, [feedback, dialog]);

  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    router.push(hrefFor({
      search: String(form.get("search") ?? "").trim(),
      suspended: suspendedFilter(String(form.get("suspended") ?? "")),
    }));
  }

  async function suspend(user: AdminUser, reason: string) {
    await suspendUser(user.userId, reason);
    setFeedback({ text: `${displayName(user)} was suspended.` });
    users.retry();
  }

  async function runAction(user: AdminUser, run: () => Promise<AdminUser>, successMessage: (updated: AdminUser) => string) {
    setFeedback(undefined);
    setBusyId(user.userId);
    try {
      setFeedback({ text: successMessage(await run()) });
      users.retry();
    } catch (error) {
      setFeedback({ text: error instanceof Error ? error.message : "The action failed. Try again.", error: true });
    } finally {
      setBusyId(null);
    }
  }

  const actions: RowActions = {
    confirm: (action, user) => {
      setFeedback(undefined);
      setDialog({ action, user });
    },
    unsuspend: (user) => {
      if (!window.confirm(`Unsuspend ${displayName(user)}? They will be able to sign in again.`)) return;
      void runAction(user, () => unsuspendUser(user.userId), () => `${displayName(user)} was unsuspended.`);
    },
    resync: (user) => {
      void runAction(
        user,
        () => resyncUser(user.userId),
        (updated) => `${displayName(user)} is ${updated.isSuspended ? "suspended" : "not suspended"} in Keycloak.`,
      );
    },
  };

  return (
    <>
      <form key={`${filters.search}|${filters.suspended}`} onSubmit={apply} role="search" aria-label="Search users" className="mt-6">
        <div className="grid max-w-2xl gap-4 sm:grid-cols-2">
          <div className="min-w-0">
            <label htmlFor="user-search" className={labelClass}>Name</label>
            <input id="user-search" name="search" type="search" defaultValue={filters.search} className={inputClass(false)} />
          </div>
          <div className="min-w-0">
            <label htmlFor="user-suspended" className={labelClass}>Status</label>
            <select id="user-suspended" name="suspended" defaultValue={filters.suspended} className={`${inputClass(false)} [color-scheme:dark]`}>
              <option value="">All users</option>
              <option value="true">Suspended</option>
              <option value="false">Not suspended</option>
            </select>
          </div>
        </div>
        <div className="mt-4 flex flex-wrap gap-3">
          <button type="submit" className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">Search</button>
          <Link href={PATH} onClick={(event) => event.currentTarget.closest("form")?.reset()} className={secondaryButton}>Clear</Link>
        </div>
      </form>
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
      {(users.status === "loading" || stale) && <Loading />}
      {users.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {users.error instanceof ApiError && users.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : users.error instanceof ApiError && users.error.status === 400 ? (
            <><p className="mb-4 text-sm text-error">This page isn’t valid.</p><Link href={hrefFor(filters)} className={secondaryButton}>Go to the first page</Link></>
          ) : (
            <><p className="mb-4 text-sm text-error">Couldn’t load users.</p><button type="button" onClick={users.retry} className={secondaryButton}>Retry</button></>
          )}
        </div>
      )}
      {users.status === "ready" && !stale && (
        <Results data={users.data.page} filters={filters} ownId={signedIn?.sub} busyId={busyId} actions={actions} />
      )}
      {dialog?.action === "suspend" && (
        <ConfirmDialog
          title="Suspend user"
          description={`${displayName(dialog.user)} won’t be able to sign in until you unsuspend them. A session that’s already open can keep working for up to 5 minutes.`}
          confirmLabel="Suspend user"
          pendingLabel="Suspending…"
          reason={{ kind: "text", label: "Reason" }}
          requiredName={displayName(dialog.user)}
          onClose={() => setDialog(null)}
          onConfirm={({ text }) => suspend(dialog.user, text)}
        />
      )}
      {dialog && organizerAction && (
        <ConfirmDialog
          title={organizerAction.label}
          description={organizerAction.description(displayName(dialog.user))}
          confirmLabel={organizerAction.label}
          pendingLabel={organizerAction.pending}
          onClose={() => setDialog(null)}
          onConfirm={async () => {
            await organizerAction.run(dialog.user.userId);
            const message = organizerAction.success(displayName(dialog.user));
            setFeedback({ text: `${message} The change applies when their session next refreshes its token (up to 5 minutes) or they sign in again.` });
          }}
        />
      )}
    </>
  );
}

type ResultsProps = {
  data: PagedResult<AdminUser>;
  filters: Filters;
  ownId: string | undefined;
  busyId: string | null;
  actions: RowActions;
};

function Results({ data: { items, totalCount, page, pageSize }, filters, ownId, busyId, actions }: ResultsProps) {
  if (totalCount === 0) return <p role="status" className="mt-6 text-sm text-on-surface-variant">{filters.search || filters.suspended ? "No users match these filters." : "No users yet."}</p>;
  const totalPages = Math.ceil(totalCount / pageSize);
  return (
    <>
      <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">{totalCount.toLocaleString()} {totalCount === 1 ? "user" : "users"}</p>
      {items.length === 0 ? (
        <p className="mt-4 text-sm text-on-surface-variant">There’s nothing on this page. <Link href={hrefFor(filters)} className={textLink}>Go to the first page</Link></p>
      ) : (
        <ul className="mt-3 grid gap-3">
          {items.map((user) => (
            <UserRow key={user.userId} user={user} own={user.userId === ownId} busy={busyId === user.userId} actions={actions} />
          ))}
        </ul>
      )}
      <nav aria-label="User pages" className="mt-6 flex flex-wrap items-center justify-between gap-3">
        {page > 1 ? <Link href={hrefFor(filters, page - 1)} className={secondaryButton}>Previous</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Previous</span>}
        <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
        {page < totalPages ? <Link href={hrefFor(filters, page + 1)} className={secondaryButton}>Next</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Next</span>}
      </nav>
    </>
  );
}

type UserRowProps = { user: AdminUser; own: boolean; busy: boolean; actions: RowActions };

function UserRow({ user, own, busy, actions }: UserRowProps) {
  const [failedAvatar, setFailedAvatar] = useState<string | null>(null);
  const name = displayName(user);
  const avatar = mediaUrl(user.avatarUrl);
  // aria-disabled keeps the button focusable while a request is running
  const unlessBusy = (action: (user: AdminUser) => void) => () => { if (!busy) action(user); };
  return (
    <li className="flex min-w-0 flex-wrap items-center gap-4 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-5">
      <span className="flex size-10 shrink-0 items-center justify-center overflow-hidden rounded-full bg-surface-high text-sm font-medium text-on-surface-variant">
        {avatar && avatar !== failedAvatar ? (
          // eslint-disable-next-line @next/next/no-img-element
          <img src={avatar} alt="" className="h-full w-full object-cover" onError={() => setFailedAvatar(avatar)} />
        ) : initial(name)}
      </span>
      <span className="min-w-0 flex-1 break-words text-sm font-medium text-primary">
        {name}
        {user.isSuspended && <span className="ml-2 align-middle"><Chip tone="danger">Suspended</Chip></span>}
      </span>
      <span className="text-xs text-on-surface-variant">Joined <time dateTime={user.createdAt} className="font-mono">{formatShortDate(user.createdAt)}</time></span>
      <span className="flex flex-wrap gap-2">
        {user.isSuspended ? (
          <button type="button" aria-disabled={busy} aria-label={`Unsuspend ${name}`} onClick={unlessBusy(actions.unsuspend)} className={rowButton}>Unsuspend</button>
        ) : !own && (
          <button type="button" aria-disabled={busy} aria-label={`Suspend ${name}`} onClick={unlessBusy((target) => actions.confirm("suspend", target))} className={`${rowButton} text-error`}>Suspend</button>
        )}
        <button type="button" aria-disabled={busy} aria-label={`Grant organizer to ${name}`} onClick={unlessBusy((target) => actions.confirm("grant", target))} className={rowButton}>Grant organizer</button>
        {!own && (
          <button type="button" aria-disabled={busy} aria-label={`Revoke organizer from ${name}`} onClick={unlessBusy((target) => actions.confirm("revoke", target))} className={rowButton}>Revoke organizer</button>
        )}
        <button type="button" aria-disabled={busy} aria-label={`Resync ${name} with Keycloak`} onClick={unlessBusy(actions.resync)} className={rowButton}>Resync</button>
      </span>
    </li>
  );
}
