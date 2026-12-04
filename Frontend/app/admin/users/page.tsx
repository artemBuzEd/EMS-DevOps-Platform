"use client";

import { Suspense, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import { ApiError, getAdminUsers, mediaUrl } from "@/lib/api";
import { formatShortDate, initial, shortUserLabel } from "@/lib/format";
import type { AdminUser, PagedResult } from "@/lib/types";
import { useResource } from "@/lib/useResource";

const PATH = "/admin/users";
const secondaryButton = "rounded border border-white/15 px-3 py-1.5 text-sm text-primary hover:border-white/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";
const textLink = "rounded underline decoration-white/25 underline-offset-4 hover:decoration-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo";

function hrefFor(search: string, page = 1) {
  const params = new URLSearchParams();
  if (search) params.set("search", search);
  if (page > 1) params.set("page", String(page));
  const query = params.toString();
  return query ? `${PATH}?${query}` : PATH;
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
  const search = params.get("search") ?? "";
  const query = new URLSearchParams();
  if (search) query.set("search", search);
  const page = params.get("page");
  if (page) query.set("page", page);
  const queryString = query.toString();
  const users = useResource(async (signal) => ({ queryString, page: await getAdminUsers(queryString, signal) }), [queryString]);
  const stale = users.status === "ready" && users.data.queryString !== queryString;

  function apply(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const term = String(new FormData(event.currentTarget).get("search") ?? "").trim();
    router.push(hrefFor(term));
  }

  return (
    <>
      <form key={search} onSubmit={apply} role="search" aria-label="Search users" className="mt-6">
        <div className="max-w-md">
          <label htmlFor="user-search" className={labelClass}>Name</label>
          <input id="user-search" name="search" type="search" defaultValue={search} className={inputClass(false)} />
        </div>
        <div className="mt-4 flex flex-wrap gap-3">
          <button type="submit" className="rounded bg-primary px-4 py-1.5 text-sm font-medium text-on-primary hover:opacity-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">Search</button>
          <Link href={PATH} onClick={(event) => event.currentTarget.closest("form")?.reset()} className={secondaryButton}>Clear</Link>
        </div>
      </form>
      {(users.status === "loading" || stale) && <Loading />}
      {users.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-6">
          {users.error instanceof ApiError && users.error.status === 403 ? (
            <p className="text-sm text-error">Not authorized</p>
          ) : users.error instanceof ApiError && users.error.status === 400 ? (
            <><p className="mb-4 text-sm text-error">This page isn’t valid.</p><Link href={hrefFor(search)} className={secondaryButton}>Go to the first page</Link></>
          ) : (
            <><p className="mb-4 text-sm text-error">Couldn’t load users.</p><button type="button" onClick={users.retry} className={secondaryButton}>Retry</button></>
          )}
        </div>
      )}
      {users.status === "ready" && !stale && <Results data={users.data.page} search={search} />}
    </>
  );
}

function Results({ data: { items, totalCount, page, pageSize }, search }: { data: PagedResult<AdminUser>; search: string }) {
  if (totalCount === 0) return <p role="status" className="mt-6 text-sm text-on-surface-variant">{search ? "No users match this search." : "No users yet."}</p>;
  const totalPages = Math.ceil(totalCount / pageSize);
  return (
    <>
      <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">{totalCount.toLocaleString()} {totalCount === 1 ? "user" : "users"}</p>
      {items.length === 0 ? (
        <p className="mt-4 text-sm text-on-surface-variant">There’s nothing on this page. <Link href={hrefFor(search)} className={textLink}>Go to the first page</Link></p>
      ) : (
        <ul className="mt-3 grid gap-3">
          {items.map((user) => <UserRow key={user.userId} user={user} />)}
        </ul>
      )}
      <nav aria-label="User pages" className="mt-6 flex flex-wrap items-center justify-between gap-3">
        {page > 1 ? <Link href={hrefFor(search, page - 1)} className={secondaryButton}>Previous</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Previous</span>}
        <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
        {page < totalPages ? <Link href={hrefFor(search, page + 1)} className={secondaryButton}>Next</Link> : <span aria-disabled="true" className="px-3 py-1.5 text-sm text-muted">Next</span>}
      </nav>
    </>
  );
}

function UserRow({ user }: { user: AdminUser }) {
  const [failedAvatar, setFailedAvatar] = useState<string | null>(null);
  const name = `${user.firstName} ${user.lastName}`.trim() || shortUserLabel(user.userId);
  const avatar = mediaUrl(user.avatarUrl);
  return (
    <li className="flex min-w-0 flex-wrap items-center gap-4 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest p-5">
      <span className="flex size-10 shrink-0 items-center justify-center overflow-hidden rounded-full bg-surface-high text-sm font-medium text-on-surface-variant">
        {avatar && avatar !== failedAvatar ? (
          // eslint-disable-next-line @next/next/no-img-element
          <img src={avatar} alt="" className="h-full w-full object-cover" onError={() => setFailedAvatar(avatar)} />
        ) : initial(name)}
      </span>
      <span className="min-w-0 flex-1 break-words text-sm font-medium text-primary">{name}</span>
      <span className="text-xs text-on-surface-variant">Joined <time dateTime={user.createdAt} className="font-mono">{formatShortDate(user.createdAt)}</time></span>
    </li>
  );
}
