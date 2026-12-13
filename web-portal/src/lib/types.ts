import type { RoomCheckItem, RoomPoint, RoomReview } from "./room-core";

export type IssueStatus = "Open" | "InProgress" | "Pending" | "InReview" | "Closed";
export type IssuePriority = "Low" | "Normal" | "High" | "Critical";
export type ImageRole = "" | "Before" | "After";
export type RoomClearanceStatus = "Pending" | "In Review" | "Hold" | "Cleared";
export type ViewerTrack = "ifc_frag" | "aps_nwd";
export type WorkspaceTabId = "setup" | "view3d" | "report" | "sync";

export interface IfcBoundsMeters {
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
  minZ: number;
  maxZ: number;
}

export interface BuildingIssueSummary {
  totalIssues: number;
  openIssues: number;
  closedIssues: number;
  lastPackageId?: string;
  lastSyncUtc?: string;
  sourceModelName?: string;
  sourceHostApp?: string;
}

export interface CloudClashReportMeta {
  id: string;
  fileName: string;
  storageKey: string;
  sizeBytes: number;
  mode: "test_definitions" | "clash_report";
  batchName: string;
  testCount: number;
  clashCount: number;
  groupCount: number;
  imageCount: number;
  uploadedAtUtc: string;
  uploadedBy: string;
}

export interface BuildingSetupState {
  coordinateMode: "Shared" | "ProjectInternal";
  floorSourceMode: "auto_ifc" | "manual";
  step1Confirmed: boolean;
  bimsyncSkipped: boolean;
  launched: boolean;
  completedAtUtc?: string;
  issueSummary?: BuildingIssueSummary;
  clashReport?: CloudClashReportMeta;
}

export interface FloorScaleData {
  widthM: number;
  aspect: number;
  unit: string;
  p1?: RoomPoint | null;
  p2?: RoomPoint | null;
  refMeters?: number | null;
  ortho?: boolean;
}

export interface RoomScheduleData {
  assignee?: string;
  startDate?: string;
  dueDate?: string;
  progress?: number | null;
  discipline?: string;
}

export interface OriginOffset {
  x: number;
  y: number;
  z: number;
  rotDeg: number;
}

export interface IfcElementIndexEntry {
  expressId: number;
  revitElementId?: string;
  globalId?: string;
  ifcType: string;
  name?: string;
  discipline: string;
  modelId: string;
}

export interface FederatedModelEntry {
  originOffset?: OriginOffset;
  id: string;
  cloudId?: string;
  name: string;
  discipline: string;
  versionTag: string;
  fileHash: string;
  sizeBytes: number;
  visible: boolean;
  elementCount: number;
  sourceKind: "demo" | "ifc" | "bimfrag";
  r2Key?: string;
  downloadUrl?: string;
  uploadedBy?: string;
  updatedAtUtc?: string;
}

export interface PlanCalibration {
  /** Floor-plan % X when PinMeters = (x0Meters, y0Meters) */
  originPctX: number;
  /** Floor-plan % Y when PinMeters = (x0Meters, y0Meters) */
  originPctY: number;
  x0Meters: number;
  y0Meters: number;
  /** Percentage of plan width per meter (+X Right) */
  pctPerMeterX: number;
  /** Percentage of plan height per meter (negative for Z-Up top-down Y inversion) */
  pctPerMeterY: number;
}

export interface ProjectSummary {
  id: string;
  projectCode: string;
  projectName: string;
  client: string;
  status: string;
  channelId?: string;
}

export interface IfcGridAxisLine {
  id: string;
  tag: string;
  axisGroup: "U" | "V" | "W";
  /** Start and end points in BIM Z-Up meters (X, Y) */
  p1: { x: number; y: number };
  p2: { x: number; y: number };
}

export interface IfcStoreyInfo {
  expressId: number;
  name: string;
  elevationMeters: number;
}

export interface GeneratedFloorPlanPayload {
  imageDataUrl: string;
  elevationMeters: number;
  cutHeightMeters: number;
  boundsMeters: { minX: number; maxX: number; minY: number; maxY: number };
  calibration: PlanCalibration;
  scale: FloorScaleData;
  gridAxes: IfcGridAxisLine[];
  storeyName?: string;
}

export interface FloorModel {
  id: string;
  buildingId: string;
  floorCode: string;
  floorName: string;
  elevationMeters?: number;
  scale?: FloorScaleData;
  planCalibration?: PlanCalibration;
  planImageUrl?: string | null;
  viewerTrack: ViewerTrack;
  modelAssetName: string;
  revision?: number;
}

export interface RoomModel {
  id: string;
  floorId: string;
  code: string;
  roomName: string;
  zone: string;
  color: string;
  polygons: RoomPoint[][];
  manualStatus: RoomClearanceStatus;
  areaSqm?: number;
  gridLine?: string;
  phase?: string;
  checkItems: RoomCheckItem[];
  review?: RoomReview;
  schedule?: RoomScheduleData;
  area?: Record<string, unknown>;
}

export interface IssueMediaReference {
  contentSha256?: string;
  dataUrl?: string;
  mediaUrl?: string;
  r2Key?: string;
  archivePackageId?: string;
  archivePath?: string;
}

export interface IssueImageEntry extends IssueMediaReference {
  id: string;
  imageRole: ImageRole;
  displayOrder: number;
  createdAtUtc: string;
  caption?: string;
}

export interface IssueTimelineEntry {
  id: string;
  kind: "Created" | "StatusChanged" | "CommentAdded" | "Updated";
  category: "COMMENT" | "STATUS" | "MEDIA" | "UPDATE" | "CREATED";
  actor: string;
  occurredAtUtc: string;
  previousValue?: string;
  newValue?: string;
  commentBody?: string;
  fieldName?: string;
}

export interface IssueElementRef {
  idKind?: "revit" | "ifcExpress";
  ifcGlobalId?: string;
  role: string;
  model: string;
  elementId: number;
}

export interface IssueAttachmentEntry extends IssueMediaReference {
  id: string;
  fileName: string;
  fileSizeBytes: number;
  createdAtUtc: string;
  mimeType?: string;
}

export interface IssueCameraPose {
  isPerspective: boolean;
  fov: number;
  posX: number;
  posY: number;
  posZ: number;
  dirX: number;
  dirY: number;
  dirZ: number;
  upX: number;
  upY: number;
  upZ: number;
  sectionBox?: {
    minX: number;
    minY: number;
    minZ: number;
    maxX: number;
    maxY: number;
    maxZ: number;
  };
}

export type IssueSourceType = "Manual" | "Clash" | "Viewpoint";
export interface IssueDeletion {
  issueId: string;
  deletedAtUtc: string;
  deletedBy?: string;
}

export interface DeletedSourceTombstone extends IssueDeletion {
  sourceType: IssueSourceType;
  sourceReference: string;
}

export interface BimIssueModel {
  sourceType?: IssueSourceType;
  sourceReference?: string;
  clashTestName?: string;
  issueType?: string;
  id: string;
  displayId: string;
  title: string;
  description: string;
  status: IssueStatus;
  priority: IssuePriority;
  discipline?: string;
  assignee: string;
  watchers: string[];
  dueDate?: string;
  level: string;
  location: string;
  rootCause: string;
  /** An omitted value in a legacy package retains the receiving issue's visibility. */
  isPublished?: boolean;
  coordinateMode: "Shared" | "ProjectInternal";
  pinMetersX?: number;
  pinMetersY?: number;
  pinMetersZ?: number;
  pin2dXPct?: number;
  pin2dYPct?: number;
  floorId?: string;
  roomId?: string;
  elementRefs: IssueElementRef[];
  images: IssueImageEntry[];
  attachments?: IssueAttachmentEntry[];
  cameraPose?: IssueCameraPose;
  deletedImageIds?: string[];
  deletedAttachmentIds?: string[];
  timeline: IssueTimelineEntry[];
  createdBy: string;
  updatedBy: string;
  updatedAtUtc: string;
  /**
   * Desktop round-trip metadata (R1). `undefined` means the Web never received the field, so
   * the exporter omits it and Desktop keeps its local value; `""` means explicitly empty.
   */
  createdAtUtc?: string;
  startDate?: string;
  issueSubtype?: string;
  closedBy?: string;
  closedAtUtc?: string;
  viewpointReference?: string;
  /** Desktop custom field values keyed by lowercase field GUID. */
  customFieldValues?: Record<string, string>;
}

/** Desktop custom field definition carried through `.bimsync` packages (`<CustomFields><Field>`). */
export interface BimCustomFieldDefinition {
  id: string;
  name: string;
  fieldType: string;
  displayOrder: number;
  isRequired: boolean;
  isActive: boolean;
  optionsText: string;
}

export interface BuildingIssueSnapshotPayload {
  projectId: string;
  buildingId: string;
  revision: number;
  watermarkPackageId: string;
  watermarkCreatedAtUtc: string | null;
  issues: BimIssueModel[];
  deletedIssueIds?: string[];
  teamMembers: TeamMemberModel[];
  lastSync: SyncImportSummary | null;
  issueSummary: BuildingIssueSummary;
  serverTimeUtc: string;
  mediaExpiresAtUtc: string;
}

export interface TeamMemberModel {
  displayName: string;
  email: string;
  role: string;
  department: string;
  disciplineCode: string;
  isAdmin: boolean;
}

/**
 * Desktop `ClashAutoAssignRule` (team_directory.json `autoAssignRules`): when a clash test name
 * contains one of the `|` / `;` separated keywords, issues created from it get this assignee and
 * default priority. Matched 1:1 with C# `ClashAutoAssignMatcher.Match` by `matchClashAutoAssignRule`.
 */
export interface ClashAutoAssignRuleModel {
  id: string;
  isActive: boolean;
  pattern: string;
  assignee: string;
  /** Absent when the Desktop rule has no default priority. */
  defaultPriority?: IssuePriority;
  updatedAtUtc?: string;
}

export interface SyncImportSummary {
  deletedSourceTombstones?: DeletedSourceTombstone[];
  packageId: string;
  sourceModelName: string;
  sourceHostApp: string;
  coordinateMode: "Shared" | "ProjectInternal";
  issueCount: number;
  imageCount: number;
  beforeCount: number;
  afterCount: number;
  teamMemberCount: number;
  tombstoneCount: number;
  /** Desktop custom field definitions from the last package, re-emitted on Web pushes (R1). */
  customFields?: BimCustomFieldDefinition[];
  /**
   * Clash auto-assign rules from the last bundled team_directory.json. `undefined` when no package
   * carried the key (older Desktop builds), `[]` when the directory explicitly has no rules.
   */
  clashAutoAssignRules?: ClashAutoAssignRuleModel[];
  /** Ring buffer (cap 32) of recently committed Cloud-Direct batchIds for retry idempotency (N05). */
  recentDirectBatchIds?: string[];
}

export interface BuildingWorkspace {
  id: string;
  buildingCode: string;
  buildingName: string;
  floors: FloorModel[];
  rooms: RoomModel[];
  issues: BimIssueModel[];
  federatedModels: FederatedModelEntry[];
  ifcGridAxes?: IfcGridAxisLine[];
  ifcStoreys?: IfcStoreyInfo[];
  ifcBoundsMeters?: IfcBoundsMeters;
  ifcMeshCount?: number;
  ifcUnitLabel?: string;
  setupState?: BuildingSetupState;
  originOffset: OriginOffset;
  uploadedPlanUrl: string | null;
  lastSync: SyncImportSummary | null;
  isImportedCoordinateMode: boolean;
  issueSummary?: BuildingIssueSummary | null;
  latestCloudPackageId?: string | null;
  latestCloudPackageIssueCount?: number;
}

export interface ProjectWorkspace {
  id: string;
  projectCode: string;
  projectName: string;
  client: string;
  status: "Active" | "Planning" | "Completed" | "Archived";
  buildings: BuildingWorkspace[];
  teamMembers: TeamMemberModel[];
  createdAtUtc: string;
  updatedAtUtc: string;
}
