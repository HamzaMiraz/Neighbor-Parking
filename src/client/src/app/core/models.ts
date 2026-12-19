export type Role = 'OWNER' | 'ADMIN' | 'MEMBER';
export type MembershipStatus = 'PENDING' | 'APPROVED' | 'REJECTED' | 'BANNED' | 'LEFT' | 'REMOVED';
export type CellType = 'EMPTY' | 'PARKING' | 'ROAD' | 'ENTRY_GATE' | 'EXIT_GATE' | 'WALL' | 'PILLAR' | 'NO_PARKING';
export type SlotStatus = 'AVAILABLE' | 'OCCUPIED';
export type CheckInType = 'SELF' | 'ADMIN_FORCE';
export type CheckoutType = 'SELF' | 'ADMIN_FORCE' | 'MEMBER_REMOVAL' | 'COMMUNITY_ARCHIVED';
export type VehicleType = 'CAR' | 'SUV' | 'MICROBUS' | 'MOTORCYCLE' | 'BICYCLE' | 'CNG' | 'TRUCK';
export type JoinPolicy = 'APPROVAL' | 'OPEN';

export const VEHICLE_TYPES: { value: VehicleType; label: string }[] = [
  { value: 'CAR', label: 'Car' },
  { value: 'SUV', label: 'SUV / Jeep' },
  { value: 'MICROBUS', label: 'Microbus / Van' },
  { value: 'MOTORCYCLE', label: 'Motorcycle' },
  { value: 'BICYCLE', label: 'Bicycle' },
  { value: 'CNG', label: 'CNG / Auto-rickshaw' },
  { value: 'TRUCK', label: 'Pickup / Truck' },
];
export const vehicleTypeLabel = (t: VehicleType | null | undefined): string =>
  VEHICLE_TYPES.find((v) => v.value === t)?.label ?? 'Car';
/** Icon name in shared/icon.ts for each vehicle type. */
export const vehicleIcon = (t: VehicleType | null | undefined): string => 'v' + (t ?? 'CAR');

export const isAdminRole = (role: Role | null | undefined): boolean => role === 'OWNER' || role === 'ADMIN';

export interface User {
  id: string;
  fullName: string;
  email: string;
  phone: string;
  vehicleName: string;
  licensePlate: string;
  vehicleType: VehicleType;
  createdAt: string;
}

export interface MyParking {
  communityId: string;
  communityName: string;
  slotId: string;
  slotName: string;
  checkedInAt: string;
}

export interface CommunityCard {
  id: string;
  name: string;
  code: string;
  description?: string;
  role: Role;
  totalSpots: number;
  availableSpots: number;
  pendingRequestCount?: number;
  myParking?: MyParking;
  isSample?: boolean;
}

export interface MyRequest {
  membershipId: string;
  communityId: string;
  communityName: string;
  communityCode: string;
  status: MembershipStatus;
  requestedAt: string;
  reason?: string;
}

export interface Dashboard {
  communities: CommunityCard[];
  pendingRequests: MyRequest[];
  activeParking: MyParking[];
}

export interface SearchResult {
  id: string;
  name: string;
  code: string;
  description?: string;
  membershipStatus?: MembershipStatus;
  joinPolicy: JoinPolicy;
  isSample: boolean;
  memberCount: number;
  totalSpots: number;
}

export interface CommunityDetail {
  id: string;
  name: string;
  code: string;
  description?: string;
  address?: string;
  role: Role;
  gridRows: number;
  gridCols: number;
  layoutVersion: number;
  mapVersion: number;
  ownerUserId: string;
  memberCount: number;
  totalSpots: number;
  availableSpots: number;
  pendingRequestCount?: number;
  createdAt: string;
  joinPolicy: JoinPolicy;
  isSample: boolean;
}

export interface Occupant {
  userId: string;
  fullName: string;
  vehicleName: string;
  vehicleType?: VehicleType;
  checkedInAt: string;
  isMe: boolean;
  licensePlate?: string;
  email?: string;
  phone?: string;
  checkInType?: CheckInType;
  occupancyId?: string;
}

export interface Cell {
  row: number;
  col: number;
  type: CellType;
  label?: string;
  slotId?: string;
  status?: SlotStatus;
  occupant?: Occupant;
}

export interface ParkingMap {
  communityId: string;
  name: string;
  code: string;
  address?: string;
  viewerRole: Role;
  viewerUserId: string;
  viewerActiveSlotId?: string;
  rows: number;
  cols: number;
  layoutVersion: number;
  mapVersion: number;
  cells: Cell[];
}

export interface ActiveSlot {
  slotId: string;
  slotName: string;
  checkedInAt: string;
}

export interface Member {
  membershipId: string;
  userId: string;
  fullName: string;
  vehicleName: string;
  vehicleType?: VehicleType;
  role: Role;
  isMe: boolean;
  email?: string;
  phone?: string;
  licensePlate?: string;
  status?: MembershipStatus;
  joinedAt?: string;
  requestedAt?: string;
  statusReason?: string;
  activeSlot?: ActiveSlot;
}

export interface JoinRequest {
  membershipId: string;
  userId: string;
  fullName: string;
  email: string;
  phone: string;
  vehicleName: string;
  licensePlate: string;
  requestedAt: string;
}

export interface Occupancy {
  id: string;
  slotId: string;
  slotName: string;
  userId: string;
  fullName: string;
  vehicleName: string;
  licensePlate?: string;
  checkInType: CheckInType;
  checkedInAt: string;
  checkedInByName?: string;
  checkedOutAt?: string;
  checkoutType?: CheckoutType;
  checkedOutByName?: string;
}

export interface AuditEntry {
  id: string;
  action: string;
  createdAt: string;
  actorUserId: string;
  actorName: string;
  targetUserId?: string;
  targetName?: string;
  targetSlotId?: string;
  targetSlotName?: string;
  metadata?: Record<string, unknown>;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface SessionInfo {
  id: string;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  userAgent?: string;
  ipAddress?: string;
  current: boolean;
}

export interface SlotDetail {
  slot: Cell;
  mapVersion: number;
  recentOccupancies?: Occupancy[];
}

export interface LayoutCellInput {
  row: number;
  col: number;
  type: CellType;
  label?: string | null;
  slotId?: string | null;
}

export interface LayoutSaveResult {
  layoutVersion: number;
  mapVersion: number;
  summary: { added: number; removed: number; renamed: number; moved: number; staticCells: number };
}

export type RealtimeEventType =
  | 'SLOT_OCCUPIED'
  | 'SLOT_RELEASED'
  | 'LAYOUT_UPDATED'
  | 'MEMBERSHIP_UPDATED'
  | 'COMMUNITY_UPDATED'
  | 'ACCESS_REVOKED'
  | 'SESSION_REVOKED';

export interface RealtimeEvent {
  id: string;
  type: RealtimeEventType;
  communityId?: string;
  slotId?: string;
  mapVersion?: number;
  timestamp: string;
  data?: {
    status?: SlotStatus | string;
    occupant?: { userId: string; fullName: string; vehicleName: string; checkedInAt: string; vehicleType?: VehicleType };
    membershipId?: string;
    kind?: string;
    layoutVersion?: number;
    reason?: string;
  };
}
