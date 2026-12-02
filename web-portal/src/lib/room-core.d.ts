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
  snapOrtho: (anchor: RoomPoint, target: RoomPoint, aspect?: number) => RoomPoint;
  insertVertex: (partsList: RoomPoint[][], partIndex: number, edgeIndex: number, pt: RoomPoint) => RoomPoint[][];
  removeVertex: (partsList: RoomPoint[][], partIndex: number, vertexIndex: number) => RoomPoint[][];
  items: (raw: unknown) => RoomCheckItem[];
  schedule: (raw: unknown) => {
    assignee: string;
    startDate: string;
    dueDate: string;
    progress: number | null;
    discipline: string;
  };
  canClear: (room: { checkItems?: RoomCheckItem[]; review?: RoomReview }) => boolean;
  status: (room: { checkItems?: RoomCheckItem[]; review?: RoomReview }) => string;
  summary: (room: { checkItems?: RoomCheckItem[] }) => string;
  computeScaleFromPoints: (p1: RoomPoint, p2: RoomPoint, realMeters: number, aspect: number) => number;
  floorScale: (raw: unknown) => {
    widthM: number;
    aspect: number;
    unit?: string;
    p1?: RoomPoint | null;
    p2?: RoomPoint | null;
    refMeters?: number | null;
    ortho?: boolean;
  } | null;
  roomMetrics: (
    room: { polygons?: RoomPoint[][]; x?: number; y?: number; w?: number; h?: number; area?: Record<string, unknown> },
    scale: unknown
  ) => {
    calcAreaSqm: number | null;
    areaSqm: number | null;
    perimeterM: number | null;
    widthM: number | null;
    heightM: number | null;
    isManual: boolean;
  };
  areaCell: (room: unknown, scale: unknown) => string;
  areaSummaryText: (rooms: unknown[], scale?: unknown) => { total: string; zones: string };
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
