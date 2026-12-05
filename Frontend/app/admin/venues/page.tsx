"use client";

import { Suspense, useEffect, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { ConfirmDialog } from "@/components/admin/ConfirmDialog";
import { inputClass, labelClass } from "@/components/events/create/formStyles";
import { deleteVenue, getAllVenues } from "@/lib/api";
import type { Venue } from "@/lib/types";
import { useResource } from "@/lib/useResource";
import { CreateVenueForm, indigoFocusClass, primaryActionClass, secondaryActionClass } from "./CreateVenueForm";

const path = "/admin/venues";
const pageSize = 20;

function hrefFor(search: string, page = 1) {
  const query = new URLSearchParams();
  if (search) query.set("search", search);
  if (page > 1) query.set("page", String(page));
  return query.size ? `${path}?${query}` : path;
}

function Loading() {
  return <p role="status" className="mt-6 text-sm text-on-surface-variant">Loading venues…</p>;
}

export default function AdminVenuesPage() {
  return (
    <Suspense fallback={<Loading />}>
      <Venues />
    </Suspense>
  );
}

function Venues() {
  const params = useSearchParams();
  const router = useRouter();
  const search = params.get("search")?.trim() ?? "";
  const requestedPage = Number(params.get("page") ?? "1");
  const venues = useResource(getAllVenues, []);
  const createButton = useRef<HTMLButtonElement>(null);
  const deleteFeedback = useRef<HTMLParagraphElement>(null);
  const [showCreate, setShowCreate] = useState(false);
  const [created, setCreated] = useState<Venue[]>([]);
  const [lastCreated, setLastCreated] = useState<Venue | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<Venue | null>(null);
  const [deletedIds, setDeletedIds] = useState(() => new Set<number>());
  const [lastDeleted, setLastDeleted] = useState<Venue | null>(null);

  const createdIds = new Set(created.map((venue) => venue.id));
  const existing = venues.status === "ready"
    ? venues.data.filter((venue) => !createdIds.has(venue.id) && !deletedIds.has(venue.id))
    : [];
  const allVenues = [...created, ...existing];
  const query = search.toLowerCase();
  const matches = query
    ? allVenues.filter((venue) => [venue.name, venue.address, venue.city, venue.country]
      .some((text) => text.toLowerCase().includes(query)))
    : allVenues;
  const totalPages = Math.max(1, Math.ceil(matches.length / pageSize));
  const page = Number.isSafeInteger(requestedPage) && requestedPage > 0 ? Math.min(requestedPage, totalPages) : 1;
  const first = (page - 1) * pageSize;
  const visible = matches.slice(first, first + pageSize);

  useEffect(() => {
    const urlPage = params.get("page");
    if (venues.status === "ready" && urlPage !== null && urlPage !== String(page)) {
      router.replace(hrefFor(search, page), { scroll: false });
    }
  }, [page, params, router, search, venues.status]);

  useEffect(() => {
    if (lastDeleted && deleteTarget === null) deleteFeedback.current?.focus();
  }, [lastDeleted, deleteTarget]);

  function submitSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const value = String(new FormData(event.currentTarget).get("search") ?? "").trim();
    router.push(hrefFor(value), { scroll: false });
  }

  function closeCreate() {
    setShowCreate(false);
    requestAnimationFrame(() => createButton.current?.focus());
  }

  function addVenue(venue: Venue) {
    setCreated((current) => [venue, ...current]);
    setLastCreated(venue);
    closeCreate();
  }

  async function removeVenue(venue: Venue, reason: string) {
    await deleteVenue(venue.id, reason);
    setDeletedIds((current) => new Set(current).add(venue.id));
    setCreated((current) => current.filter((item) => item.id !== venue.id));
    setLastCreated((current) => current?.id === venue.id ? null : current);
    setLastDeleted(venue);
  }

  return (
    <section aria-labelledby="venues-heading">
      <header className="flex flex-wrap items-center justify-between gap-4">
        <h1 id="venues-heading" className="text-[32px] leading-tight font-semibold tracking-headline text-primary">Venues</h1>
        <button
          ref={createButton}
          type="button"
          hidden={showCreate}
          onClick={() => {
            setLastCreated(null);
            setShowCreate(true);
          }}
          className={primaryActionClass}
        >
          Create venue
        </button>
      </header>
      {lastCreated && (
        <p role="status" className="mt-4 break-words text-sm text-lime">
          Created {lastCreated.name}.
          {!visible.some((venue) => venue.id === lastCreated.id) && (
            <Link href={hrefFor(lastCreated.name)} scroll={false} className="ml-2 rounded text-primary underline underline-offset-4 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">
              View venue
            </Link>
          )}
        </p>
      )}
      {lastDeleted && (
        <p ref={deleteFeedback} role="status" tabIndex={-1} className="mt-4 break-words text-sm text-lime">
          {lastDeleted.name} was deleted.
        </p>
      )}
      {showCreate && <CreateVenueForm onCreated={addVenue} onCancel={closeCreate} />}

      <form key={search} onSubmit={submitSearch} role="search" aria-label="Search venues" className={showCreate ? "mt-16" : "mt-6"}>
        <label htmlFor="admin-venue-search" className={labelClass}>Search venues</label>
        <div className="flex max-w-2xl flex-wrap items-center gap-3">
          <input
            id="admin-venue-search"
            name="search"
            type="search"
            defaultValue={search}
            placeholder="Name, address, city, or country"
            className={`${inputClass(false, indigoFocusClass)} min-w-[12rem] flex-1`}
          />
          <button type="submit" className={secondaryActionClass}>Search</button>
          {search && <Link href={path} scroll={false} className={secondaryActionClass}>Clear</Link>}
        </div>
      </form>

      {venues.status === "loading" && <Loading />}
      {venues.status === "error" && (
        <div role="alert" className="mt-6 rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-low p-6">
          <p className="mb-4 text-sm text-error">Couldn’t load venues.</p>
          <button type="button" onClick={venues.retry} className={secondaryActionClass}>Retry</button>
        </div>
      )}
      {(venues.status === "ready" || created.length > 0) && (
        matches.length === 0 ? (
          <p role="status" className="mt-6 text-sm text-on-surface-variant">
            {search ? "No venues match your search." : "No venues yet."}
          </p>
        ) : (
          <>
            <p role="status" className="mt-6 font-mono text-xs text-on-surface-variant">
              {matches.length.toLocaleString()} {matches.length === 1 ? "venue" : "venues"}
            </p>
            <VenueTable venues={visible} onDelete={(venue) => {
              setLastDeleted(null);
              setDeleteTarget(venue);
            }} />
            {totalPages > 1 && (
              <nav aria-label="Venue pages" className="mt-4 flex flex-wrap items-center justify-between gap-3">
                {page > 1 ? (
                  <Link href={hrefFor(search, page - 1)} scroll={false} className={secondaryActionClass}>Previous</Link>
                ) : <span className="px-4 py-2 text-sm text-muted">Previous</span>}
                <span className="text-sm text-on-surface-variant">Page {page} of {totalPages}</span>
                {page < totalPages ? (
                  <Link href={hrefFor(search, page + 1)} scroll={false} className={secondaryActionClass}>Next</Link>
                ) : <span className="px-4 py-2 text-sm text-muted">Next</span>}
              </nav>
            )}
          </>
        )
      )}
      {deleteTarget && (
        <ConfirmDialog
          title="Delete venue"
          description={`Permanently delete ${deleteTarget.name}?`}
          confirmLabel="Delete venue"
          pendingLabel="Deleting…"
          reason={{ kind: "text", label: "Reason (up to 500 characters)" }}
          onClose={() => setDeleteTarget(null)}
          onConfirm={({ text }) => removeVenue(deleteTarget, text)}
        />
      )}
    </section>
  );
}

function VenueTable({ venues, onDelete }: { venues: Venue[]; onDelete: (venue: Venue) => void }) {
  return (
    <div role="region" aria-label="Venue list" tabIndex={0} className="mt-3 overflow-x-auto rounded-[var(--radius-card)] border border-white/[0.08] bg-surface-lowest focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-indigo">
      <table className="w-full min-w-[860px] table-fixed text-left text-sm">
        <thead className="bg-surface-low text-xs text-on-surface-variant">
          <tr>
            <th scope="col" className="w-[22%] px-3 py-3 font-medium">Name</th>
            <th scope="col" className="px-3 py-3 font-medium">Address</th>
            <th scope="col" className="w-[12%] px-3 py-3 font-medium">City</th>
            <th scope="col" className="w-[12%] px-3 py-3 font-medium">Country</th>
            <th scope="col" className="w-28 px-3 py-3 text-right font-medium">Capacity</th>
            <th scope="col" className="w-44 px-3 py-3 font-medium">Coordinates</th>
            <th scope="col" className="w-28 px-3 py-3 text-right font-medium">Actions</th>
          </tr>
        </thead>
        <tbody className="text-on-surface-variant">
          {venues.map((venue) => (
            <tr key={venue.id} className="border-t border-white/[0.08] align-top">
              <th scope="row" className="break-words px-3 py-3 font-medium text-primary">{venue.name}</th>
              <td className="break-words px-3 py-3">{venue.address}</td>
              <td className="break-words px-3 py-3">{venue.city}</td>
              <td className="break-words px-3 py-3">{venue.country}</td>
              <td className="break-words px-3 py-3 text-right tabular-nums">{venue.capacity?.toLocaleString() ?? "—"}</td>
              <td className="px-3 py-3 tabular-nums">{venue.latitude ?? "—"}, {venue.longitude ?? "—"}</td>
              <td className="px-3 py-3 text-right">
                <button
                  type="button"
                  aria-label={`Delete ${venue.name}`}
                  onClick={() => onDelete(venue)}
                  className={secondaryActionClass}
                >
                  Delete
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
