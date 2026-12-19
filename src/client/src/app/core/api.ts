import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AuditEntry, CommunityDetail, Dashboard, JoinRequest, LayoutCellInput, LayoutSaveResult, Member, MembershipStatus,
  JoinPolicy, MyRequest, Occupancy, Paged, ParkingMap, Role, SearchResult, SessionInfo, SlotDetail, SlotStatus, User,
} from './models';

/** A normalized API failure: HTTP status, stable machine code, friendly message and optional field errors. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly fieldErrors: Record<string, string[]> = {},
  ) {
    super(message);
  }

  static from(error: unknown): ApiError {
    if (error instanceof ApiError) return error;
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { code?: string; detail?: string; errors?: Record<string, string[]> } | null;
      if (error.status === 0) {
        return new ApiError(0, 'NETWORK_ERROR', 'Cannot reach NeighborParking. Check your connection and try again.');
      }
      return new ApiError(
        error.status,
        body?.code ?? `HTTP_${error.status}`,
        body?.detail ?? (error.status >= 500 ? 'Something went wrong on our side. Please try again.' : 'The request could not be completed.'),
        body?.errors ?? {},
      );
    }
    return new ApiError(0, 'UNKNOWN', error instanceof Error ? error.message : 'Unexpected error.');
  }

  /** First message for a field, or the general message when the field has none. */
  field(name: string): string | null {
    return this.fieldErrors[name]?.[0] ?? null;
  }
}

const BASE = '/api/v1';

@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  private get<T>(url: string, params?: Record<string, string | number | undefined>): Promise<T> {
    let httpParams = new HttpParams();
    for (const [k, v] of Object.entries(params ?? {})) if (v !== undefined && v !== '') httpParams = httpParams.set(k, String(v));
    return firstValueFrom(this.http.get<T>(BASE + url, { params: httpParams }));
  }
  private post<T>(url: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<T>(BASE + url, body));
  }
  private patch<T>(url: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.patch<T>(BASE + url, body));
  }
  private put<T>(url: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(BASE + url, body));
  }
  private delete<T>(url: string): Promise<T> {
    return firstValueFrom(this.http.delete<T>(BASE + url));
  }

  // ----- Auth & profile -----
  csrf = () => this.get<void>('/auth/csrf');
  me = () => this.get<{ user: User }>('/me');
  session = () => this.get<{ user?: User | null }>('/auth/session');
  login = (email: string, password: string) => this.post<{ user: User }>('/auth/login', { email, password });
  register = (body: Partial<User> & { password: string }) => this.post<{ user: User }>('/auth/register', body);
  logout = () => this.post<void>('/auth/logout');
  refresh = () => this.post<{ user: User; expiresAt: string }>('/auth/refresh');
  updateProfile = (body: Pick<User, 'fullName' | 'phone' | 'vehicleName' | 'licensePlate' | 'vehicleType'>) => this.patch<{ user: User }>('/me', body);
  changePassword = (currentPassword: string, newPassword: string, signOutOtherSessions: boolean) =>
    this.post<void>('/me/password', { currentPassword, newPassword, signOutOtherSessions });
  sessions = () => this.get<{ sessions: SessionInfo[] }>('/me/sessions');
  revokeSession = (id: string) => this.delete<void>(`/me/sessions/${id}`);
  revokeOtherSessions = () => this.post<{ revoked: number }>('/me/sessions/revoke-others');

  // ----- Dashboard & discovery -----
  dashboard = () => this.get<Dashboard>('/dashboard');
  myRequests = () => this.get<{ requests: MyRequest[] }>('/memberships/requests/mine');
  search = (q: string) => this.get<{ results: SearchResult[] }>('/communities/search', { q });
  discover = () => this.get<{ results: SearchResult[] }>('/communities/discover');

  // ----- Communities -----
  createCommunity = (body: { name: string; description?: string; address?: string; gridRows: number; gridCols: number; joinPolicy?: JoinPolicy }) =>
    this.post<{ community: CommunityDetail }>('/communities', body);
  community = (id: string) => this.get<{ community: CommunityDetail }>(`/communities/${id}`);
  updateCommunity = (id: string, body: { name: string; description?: string; address?: string; joinPolicy?: JoinPolicy }) =>
    this.patch<{ community: CommunityDetail }>(`/communities/${id}`, body);
  archiveCommunity = (id: string, confirmName: string) => this.post<void>(`/communities/${id}/archive`, { confirmName });

  // ----- Memberships -----
  requestJoin = (id: string) => this.post<{ membershipId: string; status: MembershipStatus }>(`/communities/${id}/join-requests`);
  cancelJoin = (id: string) => this.delete<void>(`/communities/${id}/join-requests/mine`);
  joinRequests = (id: string) => this.get<{ requests: JoinRequest[] }>(`/communities/${id}/join-requests`);
  approve = (id: string, membershipId: string) => this.post<unknown>(`/communities/${id}/join-requests/${membershipId}/approve`);
  reject = (id: string, membershipId: string, reason?: string) =>
    this.post<unknown>(`/communities/${id}/join-requests/${membershipId}/reject`, { reason: reason || null });
  members = (id: string, status?: MembershipStatus) =>
    this.get<{ members: Member[]; viewerRole: Role }>(`/communities/${id}/members`, { status });
  removeMember = (id: string, membershipId: string, reason?: string) =>
    this.post<{ releasedSlotId?: string }>(`/communities/${id}/members/${membershipId}/remove`, { reason: reason || null });
  banMember = (id: string, membershipId: string, reason?: string) =>
    this.post<unknown>(`/communities/${id}/members/${membershipId}/ban`, { reason: reason || null });
  unbanMember = (id: string, membershipId: string) => this.post<unknown>(`/communities/${id}/members/${membershipId}/unban`);
  changeRole = (id: string, membershipId: string, role: Role) => this.patch<unknown>(`/communities/${id}/members/${membershipId}/role`, { role });
  transferOwnership = (id: string, membershipId: string) => this.post<unknown>(`/communities/${id}/ownership/transfer`, { membershipId });
  leave = (id: string) => this.post<void>(`/communities/${id}/leave`);

  // ----- Map, layout, occupancy -----
  map = (id: string) => this.get<ParkingMap>(`/communities/${id}/map`);
  layout = (id: string) => this.get<{ rows: number; cols: number; layoutVersion: number; cells: (LayoutCellInput & { status?: SlotStatus })[] }>(`/communities/${id}/layout`);
  slot = (id: string, slotId: string) => this.get<SlotDetail>(`/communities/${id}/slots/${slotId}`);
  saveLayout = (id: string, body: { rows: number; cols: number; layoutVersion: number; cells: LayoutCellInput[] }) =>
    this.put<LayoutSaveResult>(`/communities/${id}/layout`, body);
  checkIn = (id: string, slotId: string) => this.post<unknown>(`/communities/${id}/slots/${slotId}/check-in`);
  checkOut = (id: string, slotId: string) => this.post<unknown>(`/communities/${id}/slots/${slotId}/check-out`);
  forceCheckIn = (id: string, slotId: string, userId: string) => this.post<unknown>(`/communities/${id}/slots/${slotId}/force-check-in`, { userId });
  forceCheckOut = (id: string, slotId: string) => this.post<unknown>(`/communities/${id}/slots/${slotId}/force-check-out`);
  history = (id: string, page = 1, userId?: string) => this.get<Paged<Occupancy>>(`/communities/${id}/occupancies/history`, { page, pageSize: 20, userId });
  audit = (id: string, page = 1, action?: string) => this.get<Paged<AuditEntry>>(`/communities/${id}/audit`, { page, pageSize: 25, action });
  myOccupancies = () => this.get<{ occupancies: { communityId: string; communityName: string; slotId: string; slotName: string; checkedInAt: string }[] }>('/me/occupancies');
}
