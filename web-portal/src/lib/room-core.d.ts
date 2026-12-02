export interface RoomPoint {
  x: number;
  y: number;
}

export interface RoomCheckItem {
  id: string;
  text: string;
  status: "Pending" | "Passed" | "Issue" | "NA";
  assignee?: string;
  dueDate?: string;
  note?: string;
  evidence?: string;
  updatedAt?: string;
}

export interface RoomReview {
  source?: "ai" | "manual";
  status: "unreviewed" | "verified" | "unclear";
  evidence?: string;
  confidence?: number | null;
  labelPoint?: RoomPoint | null;
  leaderPoint?: RoomPoint | null;
  reviewedAt?: string;
}

declare const RoomCore: {
  ITEM_STATUSES: readonly ["Pending", "Passed", "Issue", "NA"];
  REVIEW_STATUSES: readonly ["unreviewed", "verified", "unclear"];
  ring: (raw: unknown) => RoomPoint[];
  polygons: (raw: unknown) => RoomPoint[][];
  bounds: (parts: RoomPoint[][]) => { x: number; y: number; w: number; h: number };
  parts: (room: { polygons?: RoomPoint[][]; x?: number; y?: number; w?: number; h?: number }) => RoomPoint[][];
  canClear: (room: { checkItems?: RoomCheckItem[]; review?: RoomReview }) => boolean;
  status: (room: { checkItems?: RoomCheckItem[]; review?: RoomReview }) => string;
  summary: (room: { checkItems?: RoomCheckItem[] }) => string;
  floorScale: (raw: unknown) => {
    widthM: number;
    aspect: number;
    unit: string;
  } | null;
  pack: (raw: unknown) => string[];
  unpack: (row: unknown[]) => {
    polygons: RoomPoint[][];
    checkItems: RoomCheckItem[];
    review: RoomReview;
    schedule: Record<string, unknown>;
    area: Record<string, unknown>;
  };
};

export default RoomCore;
