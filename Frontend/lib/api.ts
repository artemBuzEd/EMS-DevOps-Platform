import type {
  AdminComment,
  AdminEvent,
  AdminOverview,
  AdminUser,
  Comment,
  CommentModerationResult,
  CommentVersion,
  CreateEventCalendarRequest,
  CreateEventRequest,
  CreateVenueRequest,
  EventAttendee,
  EventCatalogEvent,
  EventDetails,
  EventDependents,
  EventListItem,
  EventWithOrganizer,
  ModerationPolicy,
  ModerationPolicyChange,
  ModerationPolicySettings,
  Organizer,
  PagedResult,
  UserDashboardResponse,
  UserProfileResponse,
  UserProfileUpdateRequest,
  Venue,
} from "./types";
import { authedFetch } from "./auth/authedFetch";

const BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5000";

class ApiError extends Error {
  status: number;
  constructor(status: number, message: string, readonly fieldErrors?: Record<string, string[]>) {
    super(message);
    this.status = status;
    this.name = "ApiError";
  }
}

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const res = await fetch(`${BASE_URL}${path}`, {
    signal,
    headers: { Accept: "application/json" },
  });
  if (!res.ok) {
    throw new ApiError(res.status, `GET ${path} failed (${res.status})`);
  }
  return (await res.json()) as T;
}

// Primary call: event + venue + comments + registered count.
export function getEventDetails(
  id: string,
  signal?: AbortSignal,
): Promise<EventDetails> {
  return getJson<EventDetails>(
    `/api/aggregator/event-details/${encodeURIComponent(id)}`,
    signal,
  );
}

// Secondary (fail-soft): organizer name.
export async function getOrganizer(
  id: string,
  signal?: AbortSignal,
): Promise<Organizer | null> {
  try {
    const data = await getJson<EventWithOrganizer>(
      `/api/aggregator/event-details-with-organizer/${encodeURIComponent(id)}`,
      signal,
    );
    return data.organizer ?? null;
  } catch {
    return null;
  }
}

// Secondary (fail-soft): category name for the chip.
export async function getCategory(
  id: string,
  signal?: AbortSignal,
): Promise<string | null> {
  try {
    const data = await getJson<EventCatalogEvent>(
      `/api/events/${encodeURIComponent(id)}`,
      signal,
    );
    return data.categoryName ?? null;
  } catch {
    return null;
  }
}

// Secondary (fail-soft): registered users + profiles for the read-only Attendees
// card. [AllowAnonymous] server-side, so plain getJson (no Authorization header);
// returns an empty list on any error so the page never breaks.
export async function getEventAttendees(
  id: string,
  signal?: AbortSignal,
): Promise<EventAttendee[]> {
  try {
    return await getJson<EventAttendee[]>(
      `/api/users/UserEventCalendar/UserInfoByEventId/${encodeURIComponent(id)}`,
      signal,
    );
  } catch {
    return [];
  }
}

// ── Public event listing (home page `/`) ────────────────────────────────────
// All token-free via getJson — the page is public, so we deliberately do NOT go
// through authedFetch (no Authorization header is sent for anonymous visitors).
//
// Caching: a tiny time-boxed in-memory cache keyed by the full request path.
// The app uses plain fetch (not React Query/SWR), so we keep that pattern and
// implement just enough caching to satisfy "no re-fetch on tab refocus unless
// stale (>5 min)". A repeated identical request within the TTL returns the
// cached value instead of hitting the network; nothing re-fetches on focus
// because we never attach a focus listener.
const LIST_TTL_MS = 5 * 60 * 1000;
const listCache = new Map<string, { ts: number; data: unknown }>();

async function getListJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const hit = listCache.get(path);
  if (hit && Date.now() - hit.ts < LIST_TTL_MS) {
    return hit.data as T;
  }
  const data = await getJson<T>(path, signal);
  listCache.set(path, { ts: Date.now(), data });
  return data;
}

// Default landing: paginated list. EventMiniDto (widened backend-side to carry id).
export function getEvents(
  pageNumber: number,
  pageSize: number,
  signal?: AbortSignal,
): Promise<PagedResult<EventListItem>> {
  return getListJson<PagedResult<EventListItem>>(
    `/api/events?pageNumber=${pageNumber}&pageSize=${pageSize}`,
    signal,
  );
}

// "Upcoming only" toggle: paginated list of events that haven't started yet.
export function getUpcomingEvents(
  pageNumber: number,
  pageSize: number,
  signal?: AbortSignal,
): Promise<PagedResult<EventListItem>> {
  return getListJson<PagedResult<EventListItem>>(
    `/api/events/upcoming?pageNumber=${pageNumber}&pageSize=${pageSize}`,
    signal,
  );
}

// Text search. Returns a full (non-paged) list — no pageNumber/pageSize accepted.
export function searchEvents(
  text: string,
  signal?: AbortSignal,
): Promise<EventListItem[]> {
  return getListJson<EventListItem[]>(
    `/api/events/searchText/${encodeURIComponent(text)}`,
    signal,
  );
}

// Date range. Returns a full (non-paged) list. Dates are ISO strings; the route
// binds them to DateTime server-side.
export function getEventsByDateRange(
  fromIso: string,
  toIso: string,
  signal?: AbortSignal,
): Promise<EventListItem[]> {
  return getListJson<EventListItem[]>(
    `/api/events/dateRange/${encodeURIComponent(fromIso)}/${encodeURIComponent(toIso)}`,
    signal,
  );
}

// ── User dashboard ─────────────────────────────────────────────────────────
// The dashboard always belongs to the signed-in user: the aggregator derives
// the user from the access token (`sub`), so no id is sent from here. Cached
// for the lifetime of the tab so navigating away and back doesn't re-hit the
// aggregator — a single value since there's only ever the current user.
// Primary call: profile + joined-event calendars + comment activity. Goes
// through authedFetch, which attaches the bearer token, refreshes it before
// expiry, and retries once on a 401.
export async function getUserDashboard(
  signal?: AbortSignal,
): Promise<UserDashboardResponse> {
  const res = await authedFetch(`${BASE_URL}/api/aggregator/user-dashboard`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) {
    throw new ApiError(
      res.status,
      `GET user-dashboard failed (${res.status})`,
    );
  }
  return (await res.json()) as UserDashboardResponse;
}

export async function getAdminOverview(signal?: AbortSignal): Promise<AdminOverview> {
  const res = await authedFetch(`${BASE_URL}/api/aggregator/admin/overview`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) {
    throw new ApiError(res.status, `GET admin overview failed (${res.status})`);
  }
  return (await res.json()) as AdminOverview;
}

// `query` holds the filters and page exactly as they appear in the page URL.
export async function getAdminUsers(query: string, signal?: AbortSignal): Promise<PagedResult<AdminUser>> {
  const res = await authedFetch(`${BASE_URL}/api/users/admin/users?${query}`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new ApiError(res.status, `GET admin users failed (${res.status})`);
  return (await res.json()) as PagedResult<AdminUser>;
}

export function suspendUser(userId: string, reason: string) {
  return userAction(userId, "suspend", { reason });
}

export function unsuspendUser(userId: string) {
  return userAction(userId, "unsuspend");
}

export function resyncUser(userId: string) {
  return userAction(userId, "resync");
}

export function grantOrganizer(userId: string) {
  return userAction(userId, "organizer/grant");
}

export function revokeOrganizer(userId: string) {
  return userAction(userId, "organizer/revoke");
}

async function userAction(userId: string, action: string, body?: object): Promise<AdminUser> {
  const res = await authedFetch(`${BASE_URL}/api/users/admin/users/${encodeURIComponent(userId)}/${action}`, {
    method: "POST",
    headers: body
      ? { Accept: "application/json", "Content-Type": "application/json" }
      : { Accept: "application/json" },
    body: body ? JSON.stringify(body) : undefined,
  });
  if (!res.ok) throw new ApiError(res.status, await problemMessage(res));
  return (await res.json()) as AdminUser;
}

async function problemMessage(
  res: Response,
  { includeFieldErrors = false }: { includeFieldErrors?: boolean } = {},
): Promise<string> {
  try {
    const problem = (await res.json()) as {
      detail?: unknown;
      errors?: Record<string, string[]>;
    } | null;
    if (typeof problem?.detail === "string" && problem.detail) return problem.detail;
    if (includeFieldErrors) {
      const message = Object.values(problem?.errors ?? {}).flat().find(
        (error) => typeof error === "string" && error.length > 0,
      );
      if (message) return message;
    }
  } catch {
    // empty or non json body
  }
  if (res.status === 401) return "Your session has expired. Sign in again.";
  if (res.status === 403) return "You’re not authorized to manage users.";
  return `The request failed (${res.status}).`;
}

// query is the filters and page as they appear in the page url
export async function getAdminEvents(query: string, signal?: AbortSignal): Promise<PagedResult<AdminEvent>> {
  const res = await authedFetch(`${BASE_URL}/api/events/admin?${query}`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new ApiError(res.status, `GET admin events failed (${res.status})`);
  return (await res.json()) as PagedResult<AdminEvent>;
}

export async function getEventDependents(eventId: string, signal?: AbortSignal): Promise<EventDependents> {
  const res = await authedFetch(`${BASE_URL}/api/users/admin/events/${encodeURIComponent(eventId)}/dependents`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new ApiError(res.status, `Couldn’t load event dependents (${res.status}).`);
  const counts = (await res.json()) as Partial<EventDependents> | null;
  if (!counts || typeof counts.comments !== "number" || typeof counts.calendarEntries !== "number" ||
      !Number.isSafeInteger(counts.comments) || !Number.isSafeInteger(counts.calendarEntries) ||
      counts.comments < 0 || counts.calendarEntries < 0) {
    throw new Error("Event dependent counts are unavailable.");
  }
  return { comments: counts.comments, calendarEntries: counts.calendarEntries };
}

export async function deleteAdminEvent(eventId: string, reason: string): Promise<void> {
  const res = await authedFetch(`${BASE_URL}/api/events/${encodeURIComponent(eventId)}`, {
    method: "DELETE",
    headers: { Accept: "application/json", "Content-Type": "application/json" },
    body: JSON.stringify({ reason }),
  });
  if (!res.ok) {
    let message = res.status === 403
      ? "You’re not authorized to delete this event."
      : `Couldn’t delete the event (${res.status}).`;
    const responseText = await res.text();
    try {
      const body = JSON.parse(responseText) as { message?: unknown; detail?: unknown } | null;
      if (!body) throw new Error("Empty response");
      if (typeof body.message === "string" && body.message) message = body.message;
      else if (typeof body.detail === "string" && body.detail) message = body.detail;
    } catch {
      if ((res.status === 400 || res.status === 403) && responseText &&
          res.headers.get("content-type")?.includes("text/plain")) message = responseText;
    }
    throw new ApiError(res.status, message);
  }
}

export async function getAdminComments(
  query: string,
  signal?: AbortSignal,
): Promise<PagedResult<AdminComment>> {
  const res = await authedFetch(`${BASE_URL}/api/aggregator/admin/comments?${query}`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) {
    throw new ApiError(res.status, `GET admin comments failed (${res.status})`);
  }
  return (await res.json()) as PagedResult<AdminComment>;
}

export function rejectComment(items: CommentVersion[], reasonCode: string, note: string) {
  return moderateComment("reject", { items, reasonCode, note: note || null });
}

export function approveComments(items: CommentVersion[]) {
  return moderateComment("approve", { items });
}

export function retryComments(ids: number[]) {
  return moderateComment("retry", { ids });
}

export function releaseComments(items: CommentVersion[]) {
  return moderateComment("release", { items });
}

export function restoreComment({ id, version }: CommentVersion) {
  return moderateComment(`${id}/restore`, { version });
}

async function moderateComment(path: string, body: object): Promise<CommentModerationResult> {
  const res = await authedFetch(`${BASE_URL}/api/users/admin/comments/${path}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!res.ok) {
    throw new ApiError(res.status, `Comment moderation failed (${res.status})`);
  }
  return (await res.json()) as CommentModerationResult;
}

const POLICY_BASE = `${BASE_URL}/api/users/admin/moderation-policy`;

export async function getModerationPolicy(signal?: AbortSignal): Promise<ModerationPolicy> {
  const res = await authedFetch(POLICY_BASE, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new ApiError(res.status, `GET moderation policy failed (${res.status})`);
  return (await res.json()) as ModerationPolicy;
}

export async function getModerationPolicyHistory(
  page: number,
  pageSize: number,
  signal?: AbortSignal,
): Promise<PagedResult<ModerationPolicyChange>> {
  const res = await authedFetch(`${POLICY_BASE}/history?page=${page}&pageSize=${pageSize}`, {
    signal,
    cache: "no-store",
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new ApiError(res.status, `GET moderation policy history failed (${res.status})`);
  return (await res.json()) as PagedResult<ModerationPolicyChange>;
}

// a conflict answers with the policy someone else saved
export async function updateModerationPolicy(
  body: ModerationPolicySettings & { version: number; reason: string },
): Promise<{ saved: boolean; policy: ModerationPolicy }> {
  const res = await authedFetch(POLICY_BASE, {
    method: "PUT",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  if (res.ok || res.status === 409) {
    return { saved: res.ok, policy: (await res.json()) as ModerationPolicy };
  }
  const problem = res.status === 400
    ? (await res.json().catch(() => null)) as { errors?: Record<string, string[]> } | null
    : null;
  const message = res.status === 403
    ? "You’re not authorized to change the moderation policy."
    : `Couldn’t save the policy (${res.status}).`;
  throw new ApiError(res.status, message, problem?.errors);
}

// ── Edit Profile (/settings/profile) ─────────────────────────────────────────
// The page always edits the *current* user — the caller passes the id from
// keycloak.tokenParsed.sub. The backend additionally enforces that this id matches
// the token claim, so a tampered id is rejected server-side (403). No caching here:
// edits must always reflect the latest server state.
const PROFILE_BASE = `${BASE_URL}/api/users/UserProfile`;

export async function getUserProfile(
  userId: string,
  signal?: AbortSignal,
): Promise<UserProfileResponse> {
  const res = await authedFetch(`${PROFILE_BASE}/${encodeURIComponent(userId)}`, {
    signal,
    headers: { Accept: "application/json" },
  });
  if (!res.ok) {
    throw new ApiError(res.status, `GET UserProfile failed (${res.status})`);
  }
  return (await res.json()) as UserProfileResponse;
}

export async function updateUserProfile(
  userId: string,
  body: UserProfileUpdateRequest,
  signal?: AbortSignal,
): Promise<void> {
  const res = await authedFetch(`${PROFILE_BASE}/${encodeURIComponent(userId)}`, {
    method: "PUT",
    signal,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!res.ok) {
    throw new ApiError(res.status, `PUT UserProfile failed (${res.status})`);
  }
}

// multipart/form-data, field name `file` (per backend). Returns the stored image URL.
export async function uploadAvatar(
  userId: string,
  file: File,
  signal?: AbortSignal,
): Promise<string> {
  const form = new FormData();
  form.append("file", file);
  // Note: do NOT set Content-Type — the browser sets the multipart boundary itself.
  const res = await authedFetch(`${PROFILE_BASE}/${encodeURIComponent(userId)}/avatar`, {
    method: "POST",
    signal,
    body: form,
  });
  if (!res.ok) {
    throw new ApiError(res.status, `POST avatar failed (${res.status})`);
  }
  const data = (await res.json()) as { imageUrl: string };
  return data.imageUrl;
}

export async function deleteAvatar(
  userId: string,
  signal?: AbortSignal,
): Promise<void> {
  const res = await authedFetch(`${PROFILE_BASE}/${encodeURIComponent(userId)}/avatar`, {
    method: "DELETE",
    signal,
  });
  if (!res.ok) {
    throw new ApiError(res.status, `DELETE avatar failed (${res.status})`);
  }
}

// ── Create Event (/events/new) ───────────────────────────────────────────────
// Both lookups are public read endpoints ([AllowAnonymous] server-side), so they
// use the token-free getJson — no Authorization header needed to populate the form.

// GET /api/events/categories -> string[] (distinct category names only; the
// endpoint does NOT return descriptions — see createEvent's categoryDescription).
export function getCategories(signal?: AbortSignal): Promise<string[]> {
  return getJson<string[]>("/api/events/categories", signal);
}

// GET /api/venues/GetAllVenues -> Venue[] (no backend pagination; the page
// paginates on the client). The gateway rewrites /api/venues -> /api/Venue, so
// the browser-facing path is the lowercase `venues` form.
export function getAllVenues(signal?: AbortSignal): Promise<Venue[]> {
  return getJson<Venue[]>("/api/venues/GetAllVenues", signal);
}

export async function createVenue(body: CreateVenueRequest): Promise<Venue> {
  const res = await authedFetch(`${BASE_URL}/api/venues/PostVenue`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  }, { redirectOnUnauthorized: false });
  if (!res.ok) {
    const problem = res.status === 400
      ? (await res.json().catch(() => null)) as { errors?: Record<string, string[]> } | null
      : null;
    throw new ApiError(res.status, `POST venue failed (${res.status})`, problem?.errors);
  }
  return (await res.json()) as Venue;
}

export async function deleteVenue(venueId: number, reason: string): Promise<void> {
  const res = await authedFetch(`${BASE_URL}/api/venues/Delete/${venueId}`, {
    method: "DELETE",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify({ reason }),
  });
  if (res.ok) return;

  const body = (await res.json().catch(() => null)) as { message?: unknown; upcomingEvents?: unknown } | null;
  if (res.status === 409 && typeof body?.upcomingEvents === "number") {
    const count = body.upcomingEvents;
    throw new ApiError(409, count === 1 ? "1 upcoming event uses this venue." : `${count} upcoming events use this venue.`);
  }
  if (res.status === 400 && typeof body?.message === "string") throw new ApiError(400, body.message);

  const messages: Record<number, string> = {
    400: "Enter a reason of 500 characters or fewer.",
    403: "Only admins can delete venues.",
    404: "This venue no longer exists.",
    409: "Upcoming events use this venue.",
    503: "Couldn’t check whether upcoming events use this venue. Try again.",
  };
  throw new ApiError(res.status, messages[res.status] ?? `Couldn’t delete the venue (${res.status}).`);
}

// POST /api/events -> 201 { id }. Requires the CanCreateEvent policy, so it goes
// through authedFetch (bearer token, refresh, 401 retry). On 400 the backend
// returns { message }; surface it so the form can show "Server rejected: …".
export async function createEvent(
  body: CreateEventRequest,
  signal?: AbortSignal,
): Promise<string> {
  const res = await authedFetch(`${BASE_URL}/api/events`, {
    method: "POST",
    signal,
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  if (!res.ok) {
    let message = `POST /api/events failed (${res.status})`;
    if (res.status === 400) {
      try {
        const data = (await res.json()) as { message?: string };
        if (data?.message) message = data.message;
      } catch {
        // non-JSON body — keep the generic message
      }
    }
    throw new ApiError(res.status, message);
  }
  const data = (await res.json()) as { id: string };
  return data.id;
}

// POST /api/events/{id}/picture (multipart, field `file`, <=6MB). Runs as phase 2
// after createEvent. Do NOT set Content-Type — the browser sets the boundary.
export async function uploadEventPicture(
  eventId: string,
  file: File,
  signal?: AbortSignal,
): Promise<string> {
  const form = new FormData();
  form.append("file", file);
  const res = await authedFetch(
    `${BASE_URL}/api/events/${encodeURIComponent(eventId)}/picture`,
    { method: "POST", signal, body: form },
  );
  if (!res.ok) {
    throw new ApiError(res.status, `POST event picture failed (${res.status})`);
  }
  const data = (await res.json()) as { imageUrl: string };
  return data.imageUrl;
}

// ── Event registration (event details page) ─────────────────────────────────
// POST /api/users/UserEventCalendar. [Authorize] server-side, so authedFetch.
// No registration service exists: registration_id is a random (non-unique) int and
// status is a coin-flip between "Registered" and "Pending", both generated here.
export async function registerForEvent(
  eventId: string,
  signal?: AbortSignal,
): Promise<CreateEventCalendarRequest["status"]> {
  const body: CreateEventCalendarRequest = {
    event_id: eventId,
    registration_id: Math.floor(Math.random() * 2_000_000_000) + 1,
    status: Math.random() < 0.5 ? "Registered" : "Pending",
  };
  const res = await authedFetch(`${BASE_URL}/api/users/UserEventCalendar`, {
    method: "POST",
    signal,
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  if (!res.ok) {
    throw new ApiError(res.status, `POST UserEventCalendar failed (${res.status})`);
  }
  return body.status;
}

// ── Comments (event details page) ────────────────────────────────────────────
// POST /api/users/UserComment -> 201 with the created comment. [Authorize]
// server-side, so authedFetch (bearer token, refresh, 401 retry). The 201 body
// is a UserCommentResponceDTO, which is field-for-field identical to `Comment`,
// so it's returned as-is for the caller to drop straight into the list.
export async function createComment(
  body: { event_id: string; comment: string; rating: number },
  signal?: AbortSignal,
): Promise<Comment> {
  const res = await authedFetch(`${BASE_URL}/api/users/UserComment`, {
    method: "POST",
    signal,
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  if (res.status === 400) {
    throw new ApiError(res.status, await problemMessage(res, { includeFieldErrors: true }));
  }
  if (!res.ok) {
    throw new ApiError(res.status, `POST UserComment failed (${res.status})`);
  }
  return (await res.json()) as Comment;
}

// own comments for one event including those awaiting review
export async function getMyComments(
  eventId: string,
  signal?: AbortSignal,
): Promise<Comment[]> {
  const path = `/api/users/UserComment/mine?eventId=${encodeURIComponent(eventId)}`;
  // the event page is public so a stale session must not force a sign in
  const res = await authedFetch(
    `${BASE_URL}${path}`,
    { signal, headers: { Accept: "application/json" } },
    { redirectOnUnauthorized: false },
  );
  if (!res.ok) {
    throw new ApiError(res.status, `GET ${path} failed (${res.status})`);
  }
  return (await res.json()) as Comment[];
}

// Avatars are served as relative paths (`/uploads/users/...`) from the gateway;
// resolve them against the API base so <img> loads cross-origin in dev.
export function mediaUrl(url: string | null | undefined): string | null {
  if (!url) return null;
  if (/^https?:\/\//i.test(url)) return url;
  return `${BASE_URL}${url.startsWith("/") ? "" : "/"}${url}`;
}

export { ApiError };
