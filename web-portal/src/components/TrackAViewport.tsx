"use client";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
import JSZip from "jszip";
import { bimCameraPoseToThree, bimMetersToThree, bimSectionBoxToThreeBounds, DEFAULT_ORIGIN_OFFSET, modelOriginTransform, resolveModelOriginOffset, threeToBimMeters } from "@/lib/coord-3d";
import { clearOldFragVersions, computeSha256Hex, getCachedFrag, putCachedFrag } from "@/lib/frag-cache";
import {
  extractIfcGridsAndStoreys,
} from "@/lib/ifc-grid-plan";
import { formatUploadProgressLabel, type CloudUploadProgress } from "@/lib/r2-client-upload";
import {
  batchIfcSubMeshes,
  buildFilteredIndices,
  buildStandaloneOverlayArrays,
  extractElementSliceIndices,
  findElementRangeByFaceIndex,
  raycastBatchedElementRanges,
  type BatchedElementRange,
  type RawIfcSubMesh,
} from "@/lib/ifc-mesh-batcher";
import {
  normalizeDir,
  shortestAngleDelta,
  threeMatrixInverseToCss3d,
  type Vec3,
} from "@/lib/viewcube-math";
import {
  AlertTriangle,
  Box,
  Building2,
  Camera,
  ChevronDown,
  Compass,
  Crosshair,
  Database,
  Eye,
  EyeOff,
  Globe,
  Grid3x3,
  Hand,
  Layers,
  Loader2,
  MapPin,
  Maximize2,
  MoreVertical,
  MousePointer2,
  RefreshCw,
  Rotate3d,
  RotateCcw,
  Ruler,
  Scissors,
  SlidersHorizontal,
  Trash2,
  Upload,
  Video,
  X, ArrowRight,
} from "lucide-react";
import { ViewCubeOverlay } from "./ViewCubeOverlay";
import { SectionBoxHud } from "./SectionBoxHud";
import { IfcModelUploadModal } from "./IfcModelUploadModal";
import { PushpinSettingsModal } from "./PushpinSettingsPanel";
import { Button } from "./ui/Button";
import { PushpinMarkerSvg } from "./ui/PushpinMarkerSvg";
import { RichTooltip } from "./ui/RichTooltip";
import { ViewportNavHints } from "./ViewportNavHints";
import { SplitButton } from "./ui/SplitButton";
import { ViewportToolbarMenu } from "./ui/ViewportToolbarMenu";
import {
  SpotAnnotationsOverlay,
  SpotCoordinateIcon,
  SpotElevationIcon,
  compositeSpotAnnotationsOnImage,
} from "./SpotAnnotationsOverlay";
import {
  formatRelativeStoreyElevation,
  formatSpotMainText,
  type MeasureToolMode,
  type SpotAnnotation,
  type SpotCoordNotation,
  type SpotUnit,
} from "@/lib/spot-annotation-math";
import {
  DEFAULT_WEB_PUSHPIN_SETTINGS,
  formatPushpinLabel,
  loadWebPushpinSettings,
  PUSHPIN_SETTINGS_EVENT,
  shouldShowPushpinAtDistance,
  type WebPushpinSettings,
} from "@/lib/pin-settings";
import { classifyElementRefSide } from "@/lib/element-refs";
import { formatCompactModelLabels } from "@/lib/model-pill-label";
import {
  inferElementDisciplineFromIfcType,
  resolvePreferredModelDiscipline,
} from "@/lib/model-manager-utils";
import {
  buildClashCrosshairVertices,
  CLASH_MARKER_CORE_RADIUS,
  CLASH_MARKER_HALO_INNER,
  CLASH_MARKER_HALO_OUTER,
  CLASH_MARKER_RING_INNER,
  CLASH_MARKER_RING_OUTER,
  computeClashMarkerVisuals,
} from "@/lib/clash-marker-math";
import {
  applySectionBoxOffsets,
  computeSectionHandleScreenProjection,
  formatSectionBoxToolbarSuffix,
  getSectionBoxDimensions,
  getSectionBoxFaceCenterAndNormal,
  hasSectionBoxOffsets,
  isPointInsideClipPlanes,
  resolveSectionBoxCenter,
  SECTION_BOX_BUILDING_MARGIN_M,
  SECTION_BOX_DEFAULT_STEP,
  SECTION_BOX_FACES,
  SECTION_BOX_MIN_DRAG_PIXELS_PER_METER,
  stepAllSectionBoxFaces,
  stepSectionBoxFace,
  ZERO_SECTION_BOX_OFFSETS,
  type BoxBounds3,
  type SectionBoxAnchor,
  type SectionBoxFace,
  type SectionBoxMode,
  type SectionBoxOffsets,
} from "@/lib/section-box-utils";
import {
  build3dGridLayout,
  type GridDimensionMode,
  type GridDimensionUnit,
} from "@/lib/grid-3d-math";
import type {
  BimIssueModel,
  FederatedModelEntry,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  OriginOffset,
  RoomModel,
} from "@/lib/types";

import { issueRefMatchesIfcElement, clashModelMatches, normalizeModelKey } from "@/lib/clash-dedup";
import type { ClashHighlight, ClashViewportApi } from "@/lib/clash-workspace";
import { newSpatialIssue } from "@/lib/clash-workspace";
import { clashViewpoint, spatialLocation, type ClashBatch } from "@/lib/clash-geometry";
import type { Point } from "@/lib/clash-xml-parser";
import { ClashButton } from "./ClashControls";
import {
  computeCursorDepthPan,
  computeDepthAwareDolly,
  dragToOrbitAngles,
  isNdcInView,
  orbitAroundOffAxisPivot,
  orbitFreeAroundOffAxisPivot,
  selectOrbitPivot,
  stepSmoothZoomGlide,
  type Vec3 as NavVec3,
} from "@/lib/navis-orbit-math";

/** Navisworks Navigation Bar modes for the left mouse button. */
type NavMode = "select" | "orbit" | "freeOrbit" | "pan";
/** Closest the orbit target may sit ahead of the camera (m); also the minimum wheel-zoom depth. */
const NAV_MIN_TARGET_DIST = 0.6;
const toNavVec = (v: { x: number; y: number; z: number }): NavVec3 => ({ x: v.x, y: v.y, z: v.z });

interface TrackAViewportProps {
  clashApiRef?: React.RefObject<ClashViewportApi | null>;
  activeClashHighlight?: ClashHighlight | null;
  draftPinPoint?: Point | null;
  onPinDraft?: (issue:BimIssueModel)=>void;
  onClashToggle?: ()=>void;
  clashOpen?: boolean;
  lang: "th" | "en";
  isReadOnly: boolean;
  isActive?: boolean;
  canManageModels?: boolean;
  canCaptureAfter?: boolean;
  issues: BimIssueModel[];
  selectedIssue: BimIssueModel | null;
  selectedRoom: RoomModel | null;
  activeRoomCutId: string | null;
  originOffset: OriginOffset;
  onChangeModelOriginOffset?: (model: FederatedModelEntry, offset: OriginOffset | null) => Promise<void>;
  federatedModels: FederatedModelEntry[];
  ifcGridAxes?: IfcGridAxisLine[];
  ifcStoreys?: IfcStoreyInfo[];
  onChangeOriginOffset: (next: OriginOffset) => void;
  onRegisterModel: (
    model: FederatedModelEntry,
    indexEntries: IfcElementIndexEntry[],
    replaceModelId?: string
  ) => void;
  onRemoveModel?: (model: FederatedModelEntry) => Promise<boolean | void> | boolean | void;
  onToggleModelVisible: (modelId: string) => void;
  onSelectIssue: (issueId: string) => void;
  onCaptureAfter: (dataUrl: string) => void;
  onUpdateElementIndex?: (entries: IfcElementIndexEntry[]) => void;
  onIfcMetadataExtracted?: (meta: { gridAxes: IfcGridAxisLine[]; storeys: IfcStoreyInfo[] }) => void;
  focusElementRequest?: { elementId: number; modelName?: string; idKind?: "revit" | "ifcExpress"; ifcGlobalId?: string; seq: number } | null;
  viewportCommand?: { action: ViewportCommandAction; issueId: string; seq: number } | null;
  onPublishModelToCloud?: (
    file: File,
    meta: {
      modelId: string;
      fileName: string;
      discipline: string;
      versionTag?: string;
      sourceKind: "ifc" | "bimfrag";
      fileHash: string;
      replaceModelId?: string;
      replaceFileName?: string;
    },
    options?: {
      onProgress?: (p: CloudUploadProgress) => void;
    }
  ) => Promise<unknown>;
}

export type ViewportCommandAction =
  | "focus"
  | "navisCam"
  | "isolateDim"
  | "section3m"
  | "captureAfter";

interface ViewportContextMenu {
  x: number;
  y: number;
  targetLabel: string | null;
  targetElementKey: string | null;
  focusPoint: THREE.Vector3 | null;
}

function makeElementKey(modelId?: string, expressId?: number): string | null {
  if (expressId == null) return null;
  return `${modelId || "model"}:${expressId}`;
}

function worldElementBounds(mesh: THREE.Mesh, range: BatchedElementRange): THREE.Box3 {
  const { boundsMin, boundsMax } = range;
  return new THREE.Box3(
    new THREE.Vector3(boundsMin.x, boundsMin.y, boundsMin.z),
    new THREE.Vector3(boundsMax.x, boundsMax.y, boundsMax.z),
  ).applyMatrix4(mesh.matrixWorld);
}

function alignModelOrigin(group: THREE.Object3D, model: FederatedModelEntry | undefined, building: OriginOffset, anchor: Point) {
  const { angle, translation } = modelOriginTransform(model?.originOffset, building, anchor);
  group.rotation.y = angle;
  group.position.set(translation.x, translation.y, translation.z);
  group.updateMatrixWorld(true);
}

function syncMaterialClippingPlanes(
  mat: THREE.MeshStandardMaterial | THREE.MeshLambertMaterial,
  nextPlanes: THREE.Plane[]
) {
  const cur = mat.clippingPlanes;
  if (cur === nextPlanes) return;
  if (cur && cur.length === 0 && nextPlanes.length === 0) return;
  const countChanged = (cur?.length ?? 0) !== nextPlanes.length;
  mat.clippingPlanes = nextPlanes;
  if (countChanged) {
    mat.needsUpdate = true;
  }
}

interface ClashMarkerRig {
  group: THREE.Group;
  billboardGroup: THREE.Group;
  ringMat: THREE.MeshBasicMaterial;
  haloMat: THREE.MeshBasicMaterial;
  crosshairMat: THREE.LineBasicMaterial;
  coreMat: THREE.MeshBasicMaterial;
  geometries: THREE.BufferGeometry[];
}

function syncClashMarkerTransform(marker: ClashMarkerRig, camera: THREE.Camera) {
  const dist = camera.position.distanceTo(marker.group.position);
  const vis = computeClashMarkerVisuals(dist);
  marker.group.scale.setScalar(vis.scale);
  marker.billboardGroup.quaternion.copy(camera.quaternion);
  marker.ringMat.opacity = vis.ringOpacity;
  marker.haloMat.opacity = vis.haloOpacity;
  marker.crosshairMat.opacity = vis.crosshairOpacity;
  marker.coreMat.opacity = vis.coreOpacity;
}

function disposeObjectResources(
  root: THREE.Object3D,
  sharedMaterials: ReadonlySet<THREE.Material>
): void {
  root.traverse((obj) => {
    const meshLike = obj as {
      geometry?: { dispose?: () => void };
      material?: THREE.Material | THREE.Material[];
      userData?: { origMaterial?: THREE.Material | THREE.Material[] };
    };
    if (meshLike.geometry && typeof meshLike.geometry.dispose === "function") {
      meshLike.geometry.dispose();
    }
    const mats = new Set<THREE.Material>();
    const collect = (m: THREE.Material | THREE.Material[] | undefined) => {
      if (!m) return;
      if (Array.isArray(m)) {
        for (const item of m) {
          if (item) mats.add(item);
        }
      } else {
        mats.add(m);
      }
    };
    collect(meshLike.material);
    collect(meshLike.userData?.origMaterial);
    for (const mat of mats) {
      if (sharedMaterials.has(mat)) continue;
      const spriteMat = mat as THREE.SpriteMaterial & { map?: THREE.Texture | null };
      if (spriteMat.map && typeof spriteMat.map.dispose === "function") {
        spriteMat.map.dispose();
      }
      if (typeof mat.dispose === "function") {
        mat.dispose();
      }
    }
  });
}

function clearAndDisposeGroup(
  group: THREE.Group | null | undefined,
  sharedMaterials: ReadonlySet<THREE.Material>
): void {
  if (!group) return;
  for (const child of [...group.children]) {
    disposeObjectResources(child, sharedMaterials);
  }
  group.clear();
}

export default function TrackAViewport({
  lang,
  isReadOnly,
  isActive = true,
  clashApiRef, activeClashHighlight, draftPinPoint, onPinDraft, onClashToggle, clashOpen,
  canManageModels,
  canCaptureAfter,
  issues,
  selectedIssue,
  selectedRoom,
  activeRoomCutId,
  originOffset,
  onChangeModelOriginOffset,
  federatedModels,
  ifcGridAxes = [],
  ifcStoreys = [],
  onChangeOriginOffset,
  onRegisterModel,
  onRemoveModel,
  onToggleModelVisible,
  onSelectIssue,
  onCaptureAfter,
  onIfcMetadataExtracted,
  focusElementRequest,
  viewportCommand,
  onPublishModelToCloud,
}: TrackAViewportProps) {
  const isTH = lang === "th";
  const [pinPlacementActive,setPinPlacementActive]=useState(false);
  const [pinError,setPinError]=useState("");
  const hoverPinElRef = useRef<HTMLDivElement | null>(null);
  const hoverPinCoordsElRef = useRef<HTMLSpanElement | null>(null);
  const hoverPinRafRef = useRef<number | null>(null);
  const hoverPinPendingClientRef = useRef<{ x: number; y: number } | null>(null);
  const hoverPinLastRaycastRef = useRef<{ x: number; y: number } | null>(null);
  const hoverPinHasHitRef = useRef(false);
  const liveSpotElRef = useRef<HTMLDivElement | null>(null);
  const liveSpotMainElRef = useRef<HTMLDivElement | null>(null);
  const liveSpotSubElRef = useRef<HTMLDivElement | null>(null);
  const liveSpotRafRef = useRef<number | null>(null);
  const liveSpotPendingClientRef = useRef<{ x: number; y: number } | null>(null);
  const liveSpotLastRaycastRef = useRef<{ x: number; y: number } | null>(null);
  const spotElsRef = useRef<Map<string, HTMLDivElement>>(new Map());
  const mountRectRef = useRef<DOMRect | null>(null);
  const placing=pinPlacementActive && isActive && !isReadOnly && Boolean(onPinDraft);
  const allowManageModels = canManageModels ?? !isReadOnly;
  const mountRef = useRef<HTMLDivElement | null>(null);
  const rendererRef = useRef<THREE.WebGLRenderer | null>(null);
  const sceneRef = useRef<THREE.Scene | null>(null);
  const cameraRef = useRef<THREE.PerspectiveCamera | null>(null);
  const controlsRef = useRef<OrbitControls | null>(null);
  const modelsRootRef = useRef<THREE.Group | null>(null);
  const gridLinesGroupRef = useRef<THREE.Group | null>(null);
  const measureGroupRef = useRef<THREE.Group | null>(null);
  const highlightGroupRef = useRef<THREE.Group | null>(null);
  const ghostMatRef = useRef<THREE.MeshLambertMaterial | null>(null);
  const highlightMatRef = useRef<THREE.MeshLambertMaterial | null>(null);
  const clashSideAMatRef = useRef<THREE.MeshLambertMaterial | null>(null);
  const clashSideBMatRef = useRef<THREE.MeshLambertMaterial | null>(null);
  const clashMarkerRef = useRef<ClashMarkerRig | null>(null);
  const previewPinMeshRef = useRef<THREE.Mesh | null>(null);
  const sectionHelperRef = useRef<THREE.Box3Helper | null>(null);
  const sectionFaceHighlightRef = useRef<THREE.Mesh | null>(null);
  const clipPlanesRef = useRef<THREE.Plane[]>([]);
  const animRef = useRef<number>(0);
  const viewportActiveRef = useRef(isActive);
  const resumeViewportRef = useRef<(() => void) | null>(null);
  const pausedAtRef = useRef<number | null>(null);
  const needsRenderRef = useRef<boolean>(true);
  const pinElsRef = useRef<Map<string, HTMLButtonElement>>(new Map());
  const draftPinElRef = useRef<HTMLDivElement | null>(null);
  const sectionHandleElsRef = useRef<Map<SectionBoxFace, HTMLButtonElement>>(new Map());
  const sectionHandleProjRef = useRef<
    Map<SectionBoxFace, { snx: number; sny: number; pixelsPerMeter: number }>
  >(new Map());
  const activeFaceDragRef = useRef<{
    face: SectionBoxFace;
    startX: number;
    startY: number;
    snx: number;
    sny: number;
    pixelsPerMeter: number;
    startOffsets: SectionBoxOffsets;
    moved: boolean;
    shiftKey: boolean;
  } | null>(null);

  const [sectionBoxMode, setSectionBoxMode] = useState<SectionBoxMode>("off");
  const [sectionBoxAnchor, setSectionBoxAnchor] = useState<SectionBoxAnchor>({ kind: "issue" });
  const [sectionBoxOffsets, setSectionBoxOffsets] = useState<SectionBoxOffsets>(
    ZERO_SECTION_BOX_OFFSETS
  );
  const [sectionBaseBox, setSectionBaseBox] = useState<BoxBounds3 | null>(null);
  const [sectionBoxStep, setSectionBoxStep] = useState<number>(SECTION_BOX_DEFAULT_STEP);
  const [sectionHudCollapsed, setSectionHudCollapsed] = useState<boolean>(true);
  const [showSectionHandles, setShowSectionHandles] = useState<boolean>(true);
  const [hoveredSectionFace, setHoveredSectionFace] = useState<SectionBoxFace | null>(null);
  const [draggingSectionFace, setDraggingSectionFace] = useState<SectionBoxFace | null>(null);
  const sectionBoxOn = sectionBoxMode !== "off";
  const [highlightClashOn, setHighlightClashOn] = useState(true);
  const [isolateMode, setIsolateMode] = useState<"off" | "dim" | "hide">("off");
  const isolateOn = isolateMode !== "off";
  const [measureTool, setMeasureTool] = useState<MeasureToolMode>("off");
  const lastMeasureToolRef = useRef<Exclude<MeasureToolMode, "off">>("distance");
  const measureToolRef = useRef<MeasureToolMode>(measureTool);
  measureToolRef.current = measureTool;
  const measureOn = measureTool === "distance";
  const spotToolActive = measureTool === "elevation" || measureTool === "coordinate";
  const anyMeasureActive = measureTool !== "off";
  const [spotAnnotations, setSpotAnnotations] = useState<SpotAnnotation[]>([]);
  const spotAnnotationsRef = useRef<SpotAnnotation[]>(spotAnnotations);
  spotAnnotationsRef.current = spotAnnotations;
  const [spotUnit, setSpotUnit] = useState<SpotUnit>("m");
  const spotUnitRef = useRef<SpotUnit>(spotUnit);
  spotUnitRef.current = spotUnit;
  const [spotNotation, setSpotNotation] = useState<SpotCoordNotation>("NE");
  const spotNotationRef = useRef<SpotCoordNotation>(spotNotation);
  spotNotationRef.current = spotNotation;
  const [navMode, setNavMode] = useState<NavMode>("select");
  const [measurePts, setMeasurePts] = useState<THREE.Vector3[]>([]);
  const [measureDistM, setMeasureDistM] = useState<number | null>(null);
  const [pickedElement, setPickedElement] = useState<IfcElementIndexEntry | null>(null);
  const [hiddenElementKeys, setHiddenElementKeys] = useState<string[]>([]);
  const [contextMenu, setContextMenu] = useState<ViewportContextMenu | null>(null);
  const [elementIndex, setElementIndex] = useState<IfcElementIndexEntry[]>([]);
  const [loadingMsg, setLoadingMsg] = useState("");
  const [showOriginCalib, setShowOriginCalib] = useState(false);
  const [originModelId, setOriginModelId] = useState("");
  const [originDraft, setOriginDraft] = useState<OriginOffset | null>(null);
  const [originSaving, setOriginSaving] = useState(false);
  const [originError, setOriginError] = useState("");
  const originModel = federatedModels.find(model => model.id === originModelId);
  const displayedOrigin = originModel ? originDraft ?? resolveModelOriginOffset(originModel.originOffset, originOffset) : originOffset;
  const canEditOrigin = !isReadOnly && (canManageModels ?? true);

  async function saveModelOrigin(offset: OriginOffset | null) {
    if (!originModel || !onChangeModelOriginOffset || originSaving || !canEditOrigin) return;
    setOriginSaving(true);
    setOriginError("");
    try {
      await onChangeModelOriginOffset(originModel, offset);
      setOriginDraft(null);
    } catch (error) {
      setOriginError(error instanceof Error ? error.message : String(error));
    } finally {
      setOriginSaving(false);
    }
  }
  const [modelModalState, setModelModalState] = useState<{
    open: boolean;
    mode: "add" | "replace";
    targetId?: string | null;
  }>({ open: false, mode: "add", targetId: null });
  const [modelPillMenuId, setModelPillMenuId] = useState<string | null>(null);
  const closeModelPillMenu = useCallback(() => setModelPillMenuId(null), []);

  const pinnedIssues = useMemo(
    () => issues.filter((i) => i.pinMetersX != null && i.pinMetersY != null),
    [issues]
  );

  const hasRealIfcModels = useMemo(
    () => federatedModels.some((m) => m.id !== "demo-federated" && m.sourceKind !== "demo"),
    [federatedModels]
  );

  const requestRender = useCallback(() => {
    needsRenderRef.current = true;
  }, []);
  const [show3dGrids, setShow3dGrids] = useState(true);
  const [gridDimMode, setGridDimMode] = useState<GridDimensionMode>("both");
  const [gridDimUnit, setGridDimUnit] = useState<GridDimensionUnit>("m");
  const [gridElevationOverride, setGridElevationOverride] = useState<number | null>(null);
  const [gridMenuOpen, setGridMenuOpen] = useState(false);
  const gridMenuRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (!gridMenuOpen) return;
    const onMouseDown = (e: MouseEvent) => {
      if (gridMenuRef.current && !gridMenuRef.current.contains(e.target as Node)) {
        setGridMenuOpen(false);
      }
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") setGridMenuOpen(false);
    };
    window.addEventListener("mousedown", onMouseDown);
    window.addEventListener("keydown", onKeyDown);
    return () => {
      window.removeEventListener("mousedown", onMouseDown);
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [gridMenuOpen]);
  const [pinSettings, setPinSettings] = useState<WebPushpinSettings>(DEFAULT_WEB_PUSHPIN_SETTINGS);
  const [showPushpins, setShowPushpins] = useState<boolean>(DEFAULT_WEB_PUSHPIN_SETTINGS.defaultShowPushpins);
  const [pinSettingsModalOpen, setPinSettingsModalOpen] = useState(false);
  const pinSettingsRef = useRef(pinSettings);
  pinSettingsRef.current = pinSettings;
  const showPushpinsRef = useRef(showPushpins);
  showPushpinsRef.current = showPushpins;
  const selectedIssueIdRef = useRef<string | null>(selectedIssue?.id ?? null);
  selectedIssueIdRef.current = selectedIssue?.id ?? null;

  useEffect(() => {
    const loaded = loadWebPushpinSettings();
    setPinSettings(loaded);
    setShowPushpins(loaded.defaultShowPushpins);
    const onSettingsChanged = (ev: Event) => {
      const custom = ev as CustomEvent<WebPushpinSettings>;
      if (custom.detail) {
        setPinSettings(custom.detail);
      }
    };
    window.addEventListener(PUSHPIN_SETTINGS_EVENT, onSettingsChanged);
    return () => window.removeEventListener(PUSHPIN_SETTINGS_EVENT, onSettingsChanged);
  }, []);
  const [sceneReady, setSceneReady] = useState(false);
  const [webglContextLost, setWebglContextLost] = useState(false);
  const [sceneReloadNonce, setSceneReloadNonce] = useState(0);
  const webglContextLostRef = useRef(false);
  const [sceneAnchorVersion, setSceneAnchorVersion] = useState(0);
  const [modelsMountedVersion, setModelsMountedVersion] = useState(0);
  const [ifcError, setIfcError] = useState("");

  const getSharedSceneMaterials = useCallback(
    (): Set<THREE.Material> => {
      const set = new Set<THREE.Material>();
      for (const m of [
        ghostMatRef.current,
        highlightMatRef.current,
        clashSideAMatRef.current,
        clashSideBMatRef.current,
      ]) {
        if (m) set.add(m);
      }
      return set;
    },
    []
  );
  const restoredModelIdsRef = useRef<Set<string>>(new Set());
  const failedModelIdsRef = useRef<Set<string>>(new Set());
  const sceneSessionIdRef = useRef(0);
  const modelLoadQueueRunningRef = useRef(false);
  const federatedModelsRef = useRef(federatedModels);
  federatedModelsRef.current = federatedModels;
  const isTHRef = useRef(isTH);
  isTHRef.current = isTH;
  const [loadingModelId, setLoadingModelId] = useState<string | null>(null);
  const [failedModelIds, setFailedModelIds] = useState<string[]>([]);
  const [retryNonce, setRetryNonce] = useState(0);
  const sceneAnchorRef = useRef<{ x: number; y: number; z: number }>({ x: 0, y: 0, z: 0 });
  const handleFocusIssueRef = useRef<() => void>(() => {});
  const handleRestoreNavisCameraRef = useRef<() => void>(() => {});
  const handleCaptureSnapshotRef = useRef<() => void>(() => {});
  const sectionBoxModeRef = useRef(sectionBoxMode);
  sectionBoxModeRef.current = sectionBoxMode;
  const sectionBoxOffsetsRef = useRef<SectionBoxOffsets>(sectionBoxOffsets);
  sectionBoxOffsetsRef.current = sectionBoxOffsets;
  const sectionBaseBoxRef = useRef<BoxBounds3 | null>(sectionBaseBox);
  sectionBaseBoxRef.current = sectionBaseBox;
  const activeSectionBoxRef = useRef<BoxBounds3 | null>(null);
  const showSectionHandlesRef = useRef<boolean>(showSectionHandles);
  showSectionHandlesRef.current = showSectionHandles;
  const hoveredSectionFaceRef = useRef<SectionBoxFace | null>(hoveredSectionFace);
  hoveredSectionFaceRef.current = hoveredSectionFace;
  const draggingSectionFaceRef = useRef<SectionBoxFace | null>(draggingSectionFace);
  draggingSectionFaceRef.current = draggingSectionFace;
  const activateSectionBoxRef = useRef<
    (
      nextMode: Exclude<SectionBoxMode, "pose">,
      opts?: { preferPoint?: { x: number; y: number; z: number } | null }
    ) => void
  >(() => {});
  const lastViewportCmdSeqRef = useRef(0);

  const issuesRef = useRef(issues);
  issuesRef.current = issues;
  const originRef = useRef(originOffset);
  originRef.current = originOffset;
  const draftPinPointRef = useRef<Point | null>(draftPinPoint ?? null);
  draftPinPointRef.current = draftPinPoint ?? null;
  const pickedElementRef = useRef<IfcElementIndexEntry | null>(null);
  pickedElementRef.current = pickedElement;
  const contextMenuRef = useRef<ViewportContextMenu | null>(null);
  contextMenuRef.current = contextMenu;
  const contextMenuElRef = useRef<HTMLDivElement | null>(null);
  const lastMiddleDownRef = useRef<number>(0);
  const leftDownPosRef = useRef<{ x: number; y: number } | null>(null);
  const rightDownPosRef = useRef<{ x: number; y: number } | null>(null);
  const selectedMeshCenterRef = useRef<THREE.Vector3 | null>(null);
  const pivotMarkerRef = useRef<THREE.Mesh | null>(null);
  const pinnedPivotRef = useRef<THREE.Vector3 | null>(null);
  const [hasPinnedPivot, setHasPinnedPivot] = useState(false);
  const freeOrbitTiltedRef = useRef(false);
  const syncCameraUpUpright = useCallback((cam: THREE.PerspectiveCamera | null, ctrl: OrbitControls | null) => {
    freeOrbitTiltedRef.current = false;
    if (!cam) return;
    cam.up.set(0, 1, 0);
    if (ctrl) {
      const frame = ctrl as OrbitControls & { _quat?: THREE.Quaternion; _quatInverse?: THREE.Quaternion };
      frame._quat?.set(0, 0, 0, 1);
      frame._quatInverse?.set(0, 0, 0, 1);
      ctrl.update();
    }
  }, []);
  const clearPinnedPivot = useCallback(() => {
    pinnedPivotRef.current = null;
    setHasPinnedPivot(false);
    if (pivotMarkerRef.current) {
      (pivotMarkerRef.current.material as THREE.MeshBasicMaterial).color.setHex(0xea580c);
      pivotMarkerRef.current.visible = false;
      needsRenderRef.current = true;
    }
  }, []);
  const clearPinnedPivotRef = useRef(clearPinnedPivot);
  clearPinnedPivotRef.current = clearPinnedPivot;
  const syncCameraUpUprightRef = useRef(syncCameraUpUpright);
  syncCameraUpUprightRef.current = syncCameraUpUpright;
  /** Live interaction flags read by the once-initialized pointer handlers. */
  const navInteractionRef = useRef<{ navMode: NavMode; placing: boolean; measureOn: boolean }>({
    navMode: "select",
    placing: false,
    measureOn: false,
  });
  const pressedKeysRef = useRef<Set<string>>(new Set());
  const viewCubeTransformRef = useRef<HTMLDivElement | null>(null);
  const cameraAnimRef = useRef<{
    startTheta: number;
    endTheta: number;
    startPhi: number;
    endPhi: number;
    dist: number;
    startTime: number;
    durationMs: number;
  } | null>(null);
  const wheelZoomGoalRef = useRef<{
    cameraPos: THREE.Vector3;
    target: THREE.Vector3;
    lastFrameMs: number;
  } | null>(null);

  const animateToDirection = useCallback((dir: Vec3) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;
    wheelZoomGoalRef.current = null;
    syncCameraUpUpright(cam, ctrl);

    const unit = normalizeDir(dir);
    const curOffset = cam.position.clone().sub(ctrl.target);
    const dist = Math.max(2, curOffset.length());
    const curSph = new THREE.Spherical().setFromVector3(
      curOffset.lengthSq() > 1e-6 ? curOffset : new THREE.Vector3(10, 10, 10)
    );
    const tgtSph = new THREE.Spherical().setFromVector3(new THREE.Vector3(unit.x, unit.y, unit.z));

    cameraAnimRef.current = {
      startTheta: curSph.theta,
      endTheta: curSph.theta + shortestAngleDelta(curSph.theta, tgtSph.theta),
      startPhi: curSph.phi,
      endPhi: Math.max(0.06, Math.min(Math.PI - 0.06, tgtSph.phi)),
      dist,
      startTime: performance.now(),
      durationMs: 260,
    };
    requestRender();
  }, [requestRender]);

  const handleViewCubeDragOrbit = useCallback(
    (dx: number, dy: number) => {
      const cam = cameraRef.current;
      const ctrl = controlsRef.current;
      if (!cam || !ctrl) return;

      cameraAnimRef.current = null;
      wheelZoomGoalRef.current = null;
      syncCameraUpUpright(cam, ctrl);
      const offset = cam.position.clone().sub(ctrl.target);
      const sph = new THREE.Spherical().setFromVector3(offset);
      sph.theta -= dx * 0.012;
      sph.phi = Math.max(0.06, Math.min(Math.PI - 0.06, sph.phi - dy * 0.012));
      offset.setFromSpherical(sph);
      cam.position.copy(ctrl.target).add(offset);
      ctrl.update();
      requestRender();
    },
    [requestRender]
  );

  const selectHitObject = useCallback(
    (hit: THREE.Intersection): { element: IfcElementIndexEntry | null; center: THREE.Vector3 } => {
      const ud = hit.object.userData as {
        isBatched?: boolean;
        elementRanges?: BatchedElementRange[];
        expressId?: number;
        revitElementId?: string;
        ifcType?: string;
        name?: string;
        discipline?: string;
        modelId?: string;
      };

      if (ud.isBatched && ud.elementRanges && hit.faceIndex != null) {
        const match = findElementRangeByFaceIndex(hit.object.userData.pickRanges ?? ud.elementRanges, hit.faceIndex);
        if (match) {
          const center = hit.object.localToWorld(new THREE.Vector3(match.center.x, match.center.y, match.center.z));
          selectedMeshCenterRef.current = center.clone();
          const entry: IfcElementIndexEntry = {
            expressId: match.expressId,
            revitElementId: match.revitElementId || undefined,
            globalId: match.globalId,
            ifcType: match.ifcType || "IfcProduct",
            name: match.name || undefined,
            discipline: ud.discipline || "AR",
            modelId: ud.modelId || "",
          };
          setPickedElement(entry);
          return { element: entry, center };
        }
      }

      const box = new THREE.Box3().setFromObject(hit.object);
      const center = new THREE.Vector3();
      if (!box.isEmpty()) {
        box.getCenter(center);
      } else {
        center.copy(hit.point);
      }
      selectedMeshCenterRef.current = center.clone();

      if (ud.expressId != null) {
        const entry: IfcElementIndexEntry = {
          expressId: ud.expressId,
          revitElementId: ud.revitElementId || undefined,
          ifcType: ud.ifcType || "IfcProduct",
          name: ud.name || undefined,
          discipline: ud.discipline || "AR",
          modelId: ud.modelId || "",
        };
        setPickedElement(entry);
        return { element: entry, center };
      }

      return { element: pickedElementRef.current, center };
    },
    []
  );

  const syncLiveSectionBoxPlanes = useCallback(
    (
      base: BoxBounds3 | null,
      offsets: SectionBoxOffsets,
      activeHighlightFace: SectionBoxFace | null
    ) => {
      if (!base) {
        activeSectionBoxRef.current = null;
        if (sectionFaceHighlightRef.current) {
          sectionFaceHighlightRef.current.visible = false;
        }
        return;
      }

      const effective = applySectionBoxOffsets(base, offsets, undefined, sectionBoxModeRef.current === "pose");
      activeSectionBoxRef.current = effective;

      const planes = clipPlanesRef.current;
      if (planes.length === 6) {
        planes[0].constant = -effective.min.x;
        planes[1].constant = effective.max.x;
        planes[2].constant = -effective.min.y;
        planes[3].constant = effective.max.y;
        planes[4].constant = -effective.min.z;
        planes[5].constant = effective.max.z;
      }

      if (sectionHelperRef.current) {
        sectionHelperRef.current.box.min.set(effective.min.x, effective.min.y, effective.min.z);
        sectionHelperRef.current.box.max.set(effective.max.x, effective.max.y, effective.max.z);
      }

      const highlightMesh = sectionFaceHighlightRef.current;
      if (highlightMesh) {
        if (activeHighlightFace) {
          const { center, normal } = getSectionBoxFaceCenterAndNormal(effective, activeHighlightFace);
          const dims = getSectionBoxDimensions(effective);
          const nudge = 0.005;
          highlightMesh.position.set(
            center.x + normal.x * nudge,
            center.y + normal.y * nudge,
            center.z + normal.z * nudge
          );
          if (activeHighlightFace === "top" || activeHighlightFace === "bottom") {
            highlightMesh.rotation.set(Math.PI / 2, 0, 0);
            highlightMesh.scale.set(dims.widthX, dims.depthY, 1);
          } else if (activeHighlightFace === "right" || activeHighlightFace === "left") {
            highlightMesh.rotation.set(0, Math.PI / 2, 0);
            highlightMesh.scale.set(dims.depthY, dims.heightZ, 1);
          } else {
            highlightMesh.rotation.set(0, 0, 0);
            highlightMesh.scale.set(dims.widthX, dims.heightZ, 1);
          }
          highlightMesh.visible = true;
        } else {
          highlightMesh.visible = false;
        }
      }

      requestRender();
    },
    [requestRender]
  );

  const resetSectionBoxOffsetsState = useCallback(() => {
    sectionBoxOffsetsRef.current = ZERO_SECTION_BOX_OFFSETS;
    setSectionBoxOffsets(ZERO_SECTION_BOX_OFFSETS);
    hoveredSectionFaceRef.current = null;
    setHoveredSectionFace(null);
    draggingSectionFaceRef.current = null;
    setDraggingSectionFace(null);
  }, []);

  const activateSectionBox = useCallback(
    (
      nextMode: Exclude<SectionBoxMode, "pose">,
      opts?: { preferPoint?: { x: number; y: number; z: number } | null }
    ) => {
      resetSectionBoxOffsetsState();

      if (nextMode === "off") {
        if (sectionBoxModeRef.current === "building") {
          setSectionBoxStep(SECTION_BOX_DEFAULT_STEP);
        }
        setSectionBoxMode("off");
        setSectionBoxAnchor({ kind: "issue" });
        return;
      }

      if (nextMode === "building") {
        setSectionBoxStep(5);
        setSectionBoxAnchor({ kind: "issue" });
        setSectionBoxMode("building");
        return;
      }

      if (sectionBoxModeRef.current === "building") {
        setSectionBoxStep(SECTION_BOX_DEFAULT_STEP);
      }

      if (opts?.preferPoint) {
        setSectionBoxAnchor({
          kind: "point",
          center: {
            x: opts.preferPoint.x,
            y: opts.preferPoint.y,
            z: opts.preferPoint.z,
          },
        });
        setSectionBoxMode(nextMode);
        return;
      }

      const wasOff = sectionBoxModeRef.current === "off" || sectionBoxModeRef.current === "pose";
      if (wasOff || nextMode === "fit") {
        const hasIssuePin =
          selectedIssue?.pinMetersX != null && selectedIssue?.pinMetersY != null;
        const hasIssueRefsForFit =
          nextMode === "fit" && Boolean(selectedIssue?.elementRefs?.length);

        if (hasIssuePin || hasIssueRefsForFit) {
          setSectionBoxAnchor({ kind: "issue" });
        } else if (pickedElementRef.current && selectedMeshCenterRef.current) {
          setSectionBoxAnchor({
            kind: "point",
            center: {
              x: selectedMeshCenterRef.current.x,
              y: selectedMeshCenterRef.current.y,
              z: selectedMeshCenterRef.current.z,
            },
          });
        } else {
          setSectionBoxAnchor({ kind: "issue" });
        }
      }

      setSectionBoxMode(nextMode);
    },
    [resetSectionBoxOffsetsState, selectedIssue]
  );
  activateSectionBoxRef.current = activateSectionBox;

  useEffect(() => {
    setSectionBoxAnchor({ kind: "issue" });
    setSectionBoxMode(mode => mode === "pose" ? "off" : mode);
    resetSectionBoxOffsetsState();
  }, [resetSectionBoxOffsetsState, selectedIssue?.id]);

  const handleResetView = useCallback(() => {
    clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
    setMeasurePts([]);
    setMeasureDistM(null);
    setMeasureTool("off");
    setSpotAnnotations([]);
    hideLiveSpotOverlay();
    setIsolateMode("off");
    setSectionBoxMode("off");
    setSectionBoxAnchor({ kind: "issue" });
    resetSectionBoxOffsetsState();
    setHiddenElementKeys([]);
    setPickedElement(null);
    selectedMeshCenterRef.current = null;
    setContextMenu(null);
    clearPinnedPivot();
    syncCameraUpUpright(cameraRef.current, controlsRef.current);
  }, [clearPinnedPivot, resetSectionBoxOffsetsState, syncCameraUpUpright]);

  const handleStepSectionBoxFace = useCallback(
    (face: SectionBoxFace, deltaOutward: number) => {
      const base = sectionBaseBoxRef.current;
      if (!base) return;
      const next = stepSectionBoxFace(base, sectionBoxOffsetsRef.current, face, deltaOutward, sectionBoxModeRef.current === "pose" ? 0 : undefined);
      sectionBoxOffsetsRef.current = next;
      setSectionBoxOffsets(next);
      syncLiveSectionBoxPlanes(
        base,
        next,
        draggingSectionFaceRef.current ?? hoveredSectionFaceRef.current
      );
    },
    [syncLiveSectionBoxPlanes]
  );

  const handleStepAllSectionBoxFaces = useCallback(
    (deltaOutward: number) => {
      const base = sectionBaseBoxRef.current;
      if (!base) return;
      const next = stepAllSectionBoxFaces(base, sectionBoxOffsetsRef.current, deltaOutward);
      sectionBoxOffsetsRef.current = next;
      setSectionBoxOffsets(next);
      syncLiveSectionBoxPlanes(
        base,
        next,
        draggingSectionFaceRef.current ?? hoveredSectionFaceRef.current
      );
    },
    [syncLiveSectionBoxPlanes]
  );

  const handleHideElement = useCallback((elementKey: string | null) => {
    if (!elementKey) {
      setContextMenu(null);
      return;
    }
    setHiddenElementKeys((prev) => (prev.includes(elementKey) ? prev : [...prev, elementKey]));
    const cur = pickedElementRef.current;
    if (cur && makeElementKey(cur.modelId, cur.expressId) === elementKey) {
      setPickedElement(null);
      selectedMeshCenterRef.current = null;
    }
    setContextMenu(null);
  }, []);

  const raycastSurfaceAtClient = useCallback((clientX: number, clientY: number): THREE.Intersection | null => {
    const renderer = rendererRef.current;
    const cam = cameraRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!renderer || !cam || !modelsRoot) return null;

    const rect = mountRectRef.current ?? (mountRectRef.current = renderer.domElement.getBoundingClientRect());
    const ndc = new THREE.Vector2(
      ((clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1,
      -((clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1
    );
    const raycaster = new THREE.Raycaster();
    raycaster.setFromCamera(ndc, cam);
    const worldRay = raycaster.ray;
    const planes = clipPlanesRef.current;

    const invMat = new THREE.Matrix4();
    const localRay = new THREE.Ray();
    const hitWorld = new THREE.Vector3();
    let bestHit: THREE.Intersection | null = null;
    let bestDist = Infinity;

    const walkVisible = (obj: THREE.Object3D) => {
      if (!obj.visible) return;
      if (obj instanceof THREE.Mesh) {
        const ud = obj.userData as {
          isBatched?: boolean;
          elementRanges?: BatchedElementRange[];
          pickRanges?: BatchedElementRange[];
        };
        const pickRanges = ud.pickRanges ?? ud.elementRanges;
        const indexAttr = obj.geometry.getIndex();
        const posAttr = obj.geometry.getAttribute("position") as THREE.BufferAttribute | undefined;

        if (ud.isBatched && Array.isArray(pickRanges) && indexAttr && posAttr) {
          if (!obj.geometry.boundingBox) obj.geometry.computeBoundingBox();
          const geomBox = obj.geometry.boundingBox;
          if (!geomBox) return;
          invMat.copy(obj.matrixWorld).invert();
          localRay.copy(worldRay).applyMatrix4(invMat);
          localRay.direction.normalize();
          if (!localRay.intersectsBox(geomBox)) return;

          const mat = Array.isArray(obj.material) ? obj.material[0] : obj.material;
          const doubleSided = !mat || mat.side !== THREE.FrontSide;
          const isLocalPointAccepted =
            planes.length > 0
              ? (lx: number, ly: number, lz: number) => {
                  hitWorld.set(lx, ly, lz).applyMatrix4(obj.matrixWorld);
                  return isPointInsideClipPlanes(hitWorld, planes);
                }
              : undefined;

          const hit = raycastBatchedElementRanges(
            localRay,
            posAttr.array as Float32Array,
            indexAttr.array as Uint32Array | Uint16Array,
            pickRanges,
            { doubleSided, isLocalPointAccepted }
          );
          if (hit) {
            hitWorld
              .set(hit.pointLocal.x, hit.pointLocal.y, hit.pointLocal.z)
              .applyMatrix4(obj.matrixWorld);
            const worldDist = cam.position.distanceTo(hitWorld);
            if (worldDist < bestDist) {
              bestDist = worldDist;
              bestHit = {
                distance: worldDist,
                point: hitWorld.clone(),
                faceIndex: hit.faceIndex,
                object: obj,
              };
            }
          }
          return;
        }

        const hits = raycaster.intersectObject(obj, false);
        for (const h of hits) {
          if (h.distance < bestDist && isPointInsideClipPlanes(h.point, planes)) {
            bestDist = h.distance;
            bestHit = h;
            break;
          }
        }
        return;
      }

      for (let i = 0; i < obj.children.length; i++) {
        walkVisible(obj.children[i]);
      }
    };

    walkVisible(modelsRoot);
    return bestHit;
  }, []);

  const hideHoverPinOverlay = useCallback(() => {
    if (hoverPinRafRef.current !== null) {
      cancelAnimationFrame(hoverPinRafRef.current);
      hoverPinRafRef.current = null;
    }
    hoverPinPendingClientRef.current = null;
    hoverPinLastRaycastRef.current = null;
    hoverPinHasHitRef.current = false;
    if (hoverPinElRef.current) {
      hoverPinElRef.current.style.opacity = "0";
    }
    if (hoverPinCoordsElRef.current) {
      hoverPinCoordsElRef.current.textContent = "";
    }
    if (previewPinMeshRef.current && !draftPinPointRef.current && previewPinMeshRef.current.visible) {
      previewPinMeshRef.current.visible = false;
      requestRender();
    }
  }, [requestRender]);

  const hideLiveSpotOverlay = useCallback(() => {
    if (liveSpotRafRef.current !== null) {
      cancelAnimationFrame(liveSpotRafRef.current);
      liveSpotRafRef.current = null;
    }
    liveSpotPendingClientRef.current = null;
    liveSpotLastRaycastRef.current = null;
    if (liveSpotElRef.current) {
      liveSpotElRef.current.style.opacity = "0";
    }
    if (liveSpotMainElRef.current) {
      liveSpotMainElRef.current.textContent = "";
    }
    if (liveSpotSubElRef.current) {
      liveSpotSubElRef.current.textContent = "";
    }
  }, []);

  useEffect(() => {
    if (!spotToolActive) {
      hideLiveSpotOverlay();
      return;
    }
    mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null;
    return () => {
      hideLiveSpotOverlay();
    };
  }, [spotToolActive, hideLiveSpotOverlay]);

  useEffect(() => {
    if (!isActive || isReadOnly) setPinPlacementActive(false);
  }, [isActive, isReadOnly]);

  useEffect(() => {
    if (!placing) {
      hideHoverPinOverlay();
      return;
    }
    mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null;
    const cancel = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setPinPlacementActive(false);
        hideHoverPinOverlay();
      }
    };
    window.addEventListener("keydown", cancel);
    return () => {
      window.removeEventListener("keydown", cancel);
      hideHoverPinOverlay();
    };
  }, [placing, hideHoverPinOverlay]);

  // Sub-millisecond AABB depth estimate for wheel zoom (avoids brute-force CPU triangle raycasts on large IFCs).
  const estimateSurfaceDepthAtClient = useCallback((clientX: number, clientY: number): number | null => {
    const renderer = rendererRef.current;
    const cam = cameraRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!renderer || !cam || !modelsRoot) return null;

    const rect = renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(
      ((clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1,
      -((clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1
    );
    const raycaster = new THREE.Raycaster();
    raycaster.setFromCamera(ndc, cam);
    const worldRay = raycaster.ray;
    const planes = clipPlanesRef.current;

    const isObjectVisibleInTree = (obj: THREE.Object3D): boolean => {
      let cur: THREE.Object3D | null = obj;
      while (cur) {
        if (!cur.visible) return false;
        if (cur === modelsRoot) break;
        cur = cur.parent;
      }
      return true;
    };

    const invMat = new THREE.Matrix4();
    const localRay = new THREE.Ray();
    const elemBox = new THREE.Box3();
    const hitLocal = new THREE.Vector3();
    const hitWorld = new THREE.Vector3();
    let bestDist = Infinity;

    modelsRoot.traverse((obj) => {
      if (!(obj instanceof THREE.Mesh) || !isObjectVisibleInTree(obj)) return;
      if (!obj.geometry.boundingBox) obj.geometry.computeBoundingBox();
      const geomBox = obj.geometry.boundingBox;
      if (!geomBox) return;

      invMat.copy(obj.matrixWorld).invert();
      localRay.copy(worldRay).applyMatrix4(invMat);
      if (!localRay.intersectsBox(geomBox)) return;

      const ud = obj.userData as { isBatched?: boolean; elementRanges?: BatchedElementRange[] };
      if (ud.isBatched && Array.isArray(ud.elementRanges) && ud.elementRanges.length > 0) {
        for (const r of ud.elementRanges) {
          elemBox.min.set(r.boundsMin.x, r.boundsMin.y, r.boundsMin.z);
          elemBox.max.set(r.boundsMax.x, r.boundsMax.y, r.boundsMax.z);
          if (!localRay.intersectBox(elemBox, hitLocal)) continue;
          hitWorld.copy(hitLocal).applyMatrix4(obj.matrixWorld);
          if (!isPointInsideClipPlanes(hitWorld, planes)) continue;
          const d = cam.position.distanceTo(hitWorld);
          if (d > 0 && d < bestDist) bestDist = d;
        }
        return;
      }

      if (localRay.intersectBox(geomBox, hitLocal)) {
        hitWorld.copy(hitLocal).applyMatrix4(obj.matrixWorld);
        if (isPointInsideClipPlanes(hitWorld, planes)) {
          const d = cam.position.distanceTo(hitWorld);
          if (d > 0 && d < bestDist) bestDist = d;
        }
      }
    });

    return bestDist < Infinity ? bestDist : null;
  }, []);

  const toScenePoint = useCallback(
    (bimPt: { x: number; y: number; z: number }, offset: OriginOffset) => {
      const p = bimMetersToThree(bimPt, offset);
      const anc = sceneAnchorRef.current;
      return { x: p.x - anc.x, y: p.y - anc.y, z: p.z - anc.z };
    },
    []
  );

  const fromScenePoint = useCallback(
    (scenePt: { x: number; y: number; z: number }, offset: OriginOffset) => {
      const anc = sceneAnchorRef.current;
      return threeToBimMeters(
        { x: scenePt.x + anc.x, y: scenePt.y + anc.y, z: scenePt.z + anc.z },
        offset
      );
    },
    []
  );

  const computeRobustBounds = useCallback((root: THREE.Object3D): THREE.Box3 => {
    const items: Array<{ box: THREE.Box3; center: THREE.Vector3 }> = [];
    root.traverse((obj) => {
      if (!(obj instanceof THREE.Mesh) || !obj.visible) return;
      const ud = obj.userData as { isBatched?: boolean; elementRanges?: BatchedElementRange[] };
      if (ud.isBatched && ud.elementRanges && ud.elementRanges.length > 0) {
        for (const r of ud.elementRanges) {
          if (!Number.isFinite(r.center.x)) continue;
          const box = worldElementBounds(obj, r);
          items.push({ box, center: box.getCenter(new THREE.Vector3()) });
        }
        return;
      }
      const b = new THREE.Box3().setFromObject(obj);
      if (b.isEmpty()) return;
      const c = new THREE.Vector3();
      b.getCenter(c);
      if (!Number.isFinite(c.x) || !Number.isFinite(c.y) || !Number.isFinite(c.z)) return;
      items.push({ box: b, center: c });
    });
    const out = new THREE.Box3();
    if (items.length === 0) return out;
    if (items.length <= 3) {
      for (const it of items) out.union(it.box);
      return out;
    }

    const xs = items.map((i) => i.center.x).sort((a, b) => a - b);
    const ys = items.map((i) => i.center.y).sort((a, b) => a - b);
    const zs = items.map((i) => i.center.z).sort((a, b) => a - b);
    const mid = Math.floor(items.length / 2);
    const medCenter = new THREE.Vector3(xs[mid], ys[mid], zs[mid]);

    const dists = items.map((i) => i.center.distanceTo(medCenter)).sort((a, b) => a - b);
    const medDist = dists[mid];
    const cutoff = Math.max(500, medDist * 20);

    for (const it of items) {
      if (it.center.distanceTo(medCenter) <= cutoff) {
        out.union(it.box);
      }
    }
    if (out.isEmpty()) {
      for (const it of items) out.union(it.box);
    }
    return out;
  }, []);

  const frameCameraToRoot = useCallback(
    (root: THREE.Object3D, cam: THREE.PerspectiveCamera, ctrl: OrbitControls) => {
      const box = computeRobustBounds(root);
      if (box.isEmpty()) {
        ctrl.target.set(11, 2.0, -8);
        cam.position.set(24, 16, 12);
        cam.near = 0.1;
        cam.far = 5000;
        cam.updateProjectionMatrix();
        ctrl.update();
        requestRender();
        return;
      }

      const center = new THREE.Vector3();
      const size = new THREE.Vector3();
      box.getCenter(center);
      box.getSize(size);
      const dist = Math.max(size.x, size.y, size.z, 8) * 1.15;
      cam.near = Math.max(0.05, Math.min(2, dist / 2000));
      cam.far = Math.max(5000, dist * 40);
      cam.updateProjectionMatrix();
      ctrl.target.copy(center);
      cam.position.copy(center).add(new THREE.Vector3(dist * 0.85, dist * 0.6, dist * 0.85));
      ctrl.update();
      requestRender();
    },
    [computeRobustBounds, requestRender]
  );

  const handleZoomExtents = useCallback(() => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!cam || !ctrl || !modelsRoot) return;
    wheelZoomGoalRef.current = null;
    clearPinnedPivot();
    syncCameraUpUpright(cam, ctrl);
    frameCameraToRoot(modelsRoot, cam, ctrl);
  }, [clearPinnedPivot, frameCameraToRoot, syncCameraUpUpright]);

  const projectSectionHandlesToScreen = useCallback(() => {
    const cam = cameraRef.current;
    const renderer = rendererRef.current;
    const activeBox = activeSectionBoxRef.current;
    const handlesVisible = Boolean(activeBox && showSectionHandlesRef.current);

    if (!cam || !renderer || !handlesVisible || !activeBox) {
      for (const face of SECTION_BOX_FACES) {
        const el = sectionHandleElsRef.current.get(face);
        if (el) el.style.display = "none";
      }
      return;
    }

    const width = renderer.domElement.clientWidth;
    const height = renderer.domElement.clientHeight;
    if (width <= 0 || height <= 0) return;

    const cVec = new THREE.Vector3();
    const camPos = { x: cam.position.x, y: cam.position.y, z: cam.position.z };
    const projectToNdc = (pt: { x: number; y: number; z: number }) => {
      cVec.set(pt.x, pt.y, pt.z).project(cam);
      return { x: cVec.x, y: cVec.y, z: cVec.z };
    };

    for (const face of SECTION_BOX_FACES) {
      const el = sectionHandleElsRef.current.get(face);
      if (!el) continue;

      const proj = computeSectionHandleScreenProjection({
        box: activeBox,
        face,
        cameraPosition: camPos,
        cameraFovDeg: cam.fov,
        viewportWidth: width,
        viewportHeight: height,
        projectToNdc,
      });

      if (!proj.visible) {
        el.style.display = "none";
        continue;
      }

      sectionHandleProjRef.current.set(face, {
        snx: proj.snx,
        sny: proj.sny,
        pixelsPerMeter: proj.pixelsPerMeter,
      });

      el.style.display = "";
      el.style.transform = `translate3d(${proj.hx.toFixed(1)}px, ${proj.hy.toFixed(1)}px, 0) translate(-50%, -50%)`;

      const arrowEl = el.querySelector<HTMLElement>("[data-handle-arrow]");
      if (arrowEl) {
        arrowEl.style.transform = `rotate(${proj.angleDeg.toFixed(1)}deg)`;
      }
    }
  }, []);

  const projectPinsToScreen = useCallback(() => {
    const cam = cameraRef.current;
    const renderer = rendererRef.current;
    if (!cam || !renderer) return;
    const width = renderer.domElement.clientWidth;
    const height = renderer.domElement.clientHeight;
    if (width <= 0 || height <= 0) return;

    const projVec = new THREE.Vector3();
    const worldPosVec = new THREE.Vector3();
    const pinsEnabled = showPushpinsRef.current;
    const maxPinDist = pinSettingsRef.current.maxRenderDistanceMeters;
    const selIssueId = selectedIssueIdRef.current;

    for (const iss of issuesRef.current) {
      const el = pinElsRef.current.get(iss.id);
      if (!el) continue;
      if (!pinsEnabled || iss.pinMetersX == null || iss.pinMetersY == null) {
        el.style.display = "none";
        continue;
      }
      const p3 = toScenePoint(
        { x: iss.pinMetersX, y: iss.pinMetersY, z: iss.pinMetersZ ?? 2.8 },
        originRef.current
      );
      worldPosVec.set(p3.x, p3.y, p3.z);
      const camDist = cam.position.distanceTo(worldPosVec);
      if (!shouldShowPushpinAtDistance(camDist, maxPinDist, iss.id === selIssueId)) {
        el.style.display = "none";
        continue;
      }
      projVec.copy(worldPosVec).project(cam);
      const visible = projVec.z >= -1 && projVec.z <= 1;
      if (!visible) {
        el.style.display = "none";
        continue;
      }
      const x = (projVec.x * 0.5 + 0.5) * width;
      const y = (-projVec.y * 0.5 + 0.5) * height;
      el.style.display = "";
      el.style.transform = `translate3d(${x.toFixed(1)}px, ${y.toFixed(1)}px, 0) translate(-50%, -84.4%)`;
    }
    const draftEl = draftPinElRef.current;
    const draftPt = draftPinPointRef.current;
    if (draftEl) {
      if (!draftPt) {
        draftEl.style.display = "none";
      } else {
        const p3 = toScenePoint(draftPt, originRef.current);
        projVec.set(p3.x, p3.y, p3.z).project(cam);
        if (projVec.z < -1 || projVec.z > 1) {
          draftEl.style.display = "none";
        } else {
          const dx = (projVec.x * 0.5 + 0.5) * width;
          const dy = (-projVec.y * 0.5 + 0.5) * height;
          draftEl.style.display = "";
          draftEl.style.transform = `translate3d(${dx.toFixed(1)}px, ${dy.toFixed(1)}px, 0) translate(-50%, -100%)`;
        }
      }
    }
    for (const ann of spotAnnotationsRef.current) {
      const el = spotElsRef.current.get(ann.id);
      if (!el) continue;
      const p3 = toScenePoint(ann.bimMeters, originRef.current);
      projVec.set(p3.x, p3.y, p3.z).project(cam);
      if (projVec.z < -1 || projVec.z > 1) {
        el.style.display = "none";
        continue;
      }
      const sx = (projVec.x * 0.5 + 0.5) * width;
      const sy = (-projVec.y * 0.5 + 0.5) * height;
      el.style.display = "";
      el.style.left = `${Math.round(sx)}px`;
      el.style.top = `${Math.round(sy)}px`;
    }
    projectSectionHandlesToScreen();
  }, [projectSectionHandlesToScreen, toScenePoint]);

  useEffect(() => {
    projectPinsToScreen();
  }, [spotAnnotations, projectPinsToScreen]);

  // Initialize Three.js WebGL2 Scene cleanly once (or after manual WebGL context recovery)
  useEffect(() => {
    const container = mountRef.current;
    if (!container) return;

    webglContextLostRef.current = false;
    setWebglContextLost(false);

    const scene = new THREE.Scene();
    scene.background = new THREE.Color(0xdce7f3);
    sceneRef.current = scene;

    const camera = new THREE.PerspectiveCamera(48, Math.max(1, container.clientWidth) / Math.max(1, container.clientHeight), 0.1, 2000);
    camera.position.set(24, 16, 12);
    cameraRef.current = camera;

    const renderer = new THREE.WebGLRenderer({
      antialias: true,
      powerPreference: "high-performance",
      preserveDrawingBuffer: false,
    });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.5));
    renderer.setSize(container.clientWidth, container.clientHeight);
    renderer.localClippingEnabled = true;
    renderer.domElement.style.display = "block";
    rendererRef.current = renderer;
    container.appendChild(renderer.domElement);

    const controls = new OrbitControls(camera, renderer.domElement);
    // Crisp 1:1 manual navigation like Navisworks / Revit: releasing the mouse stops instantly.
    // Smooth easing is kept only for fly-to / presets / focus (cameraAnimRef tweens).
    controls.enableDamping = false;
    controls.screenSpacePanning = true;
    // Wheel zoom is handled by the depth-aware dolly below (OrbitControls only keeps touch pinch).
    controls.zoomToCursor = false;
    controls.minPolarAngle = 0.05;
    controls.maxPolarAngle = Math.PI - 0.05;
    controls.mouseButtons = {
      LEFT: null,
      MIDDLE: null,
      RIGHT: null,
    };
    controls.target.set(11, 2.0, -8);
    controls.update();
    controlsRef.current = controls;

    const markDirty = () => {
      needsRenderRef.current = true;
    };
    controls.addEventListener("change", markDirty);

    const dom = renderer.domElement;

    const onWebglContextLost = (ev: Event) => {
      ev.preventDefault();
      webglContextLostRef.current = true;
      setWebglContextLost(true);
      if (animRef.current) {
        cancelAnimationFrame(animRef.current);
        animRef.current = 0;
      }
    };
    const onWebglContextRestored = () => {
      webglContextLostRef.current = false;
      setWebglContextLost(false);
      needsRenderRef.current = true;
      resumeViewportRef.current?.();
    };
    dom.addEventListener("webglcontextlost", onWebglContextLost);
    dom.addEventListener("webglcontextrestored", onWebglContextRestored);

    const showPivotAt = (pt: THREE.Vector3, pinned = false) => {
      if (!pivotMarkerRef.current) return;
      pivotMarkerRef.current.position.copy(pt);
      (pivotMarkerRef.current.material as THREE.MeshBasicMaterial).color.setHex(
        pinned ? 0x10b981 : 0xea580c
      );
      pivotMarkerRef.current.visible = true;
      needsRenderRef.current = true;
    };

    const hidePivot = () => {
      if (!pivotMarkerRef.current) return;
      if (pinnedPivotRef.current) {
        pivotMarkerRef.current.position.copy(pinnedPivotRef.current);
        (pivotMarkerRef.current.material as THREE.MeshBasicMaterial).color.setHex(0x10b981);
        pivotMarkerRef.current.visible = true;
      } else {
        pivotMarkerRef.current.visible = false;
      }
      needsRenderRef.current = true;
    };

    // True off-axis pivot orbit + 1:1 cursor-depth pan (Navisworks parity).
    let orbitDrag: { pointerId: number; lastX: number; lastY: number; pivot: THREE.Vector3; free: boolean } | null = null;
    let panDrag: {
      pointerId: number;
      startX: number;
      startY: number;
      lastX: number;
      lastY: number;
      depth: number;
      active: boolean;
    } | null = null;
    const activeTouchIds = new Set<number>();

    const beginPivotOrbit = (e: PointerEvent, free: boolean) => {
      if (!controls.enabled) return false;
      if (!free && freeOrbitTiltedRef.current) {
        syncCameraUpUprightRef.current(camera, controls);
      }
      const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
      const selected = selectedMeshCenterRef.current;
      const selectedInView = selected ? isNdcInView(toNavVec(selected.clone().project(camera))) : false;
      let centerHit: NavVec3 | null = null;
      if (!hit && !selectedInView) {
        const rect = dom.getBoundingClientRect();
        const c = raycastSurfaceAtClient(rect.left + rect.width / 2, rect.top + rect.height / 2);
        centerHit = c ? toNavVec(c.point) : null;
      }
      const choice = selectOrbitPivot({
        pinnedPivot: pinnedPivotRef.current ? toNavVec(pinnedPivotRef.current) : null,
        preferSelectionOverCursor: true,
        cursorHit: hit ? toNavVec(hit.point) : null,
        selectedCenter: selected ? toNavVec(selected) : null,
        isSelectedInView: selectedInView,
        screenCenterHit: centerHit,
        fallbackTarget: toNavVec(controls.target),
      });
      orbitDrag = {
        pointerId: e.pointerId,
        lastX: e.clientX,
        lastY: e.clientY,
        pivot: new THREE.Vector3(choice.point.x, choice.point.y, choice.point.z),
        free,
      };
      panDrag = null;
      cameraAnimRef.current = null;
      wheelZoomGoalRef.current = null;
      try {
        dom.setPointerCapture(e.pointerId);
      } catch {
        /* Synthetic events cannot be captured. */
      }
      showPivotAt(orbitDrag.pivot, choice.source === "pinned");
      e.preventDefault();
      e.stopImmediatePropagation();
      return true;
    };

    const beginCursorPan = (e: PointerEvent, immediate: boolean) => {
      if (!controls.enabled) return false;
      const est = estimateSurfaceDepthAtClient(e.clientX, e.clientY);
      const fallbackDepth = camera.position.distanceTo(controls.target);
      const depth = Math.max(
        NAV_MIN_TARGET_DIST,
        est != null && Number.isFinite(est) && est > 0 ? est : fallbackDepth
      );
      panDrag = {
        pointerId: e.pointerId,
        startX: e.clientX,
        startY: e.clientY,
        lastX: e.clientX,
        lastY: e.clientY,
        depth,
        active: immediate,
      };
      orbitDrag = null;
      cameraAnimRef.current = null;
      wheelZoomGoalRef.current = null;
      if (immediate) {
        try {
          dom.setPointerCapture(e.pointerId);
        } catch {
          /* Synthetic events cannot be captured. */
        }
        e.preventDefault();
        e.stopImmediatePropagation();
      }
      return true;
    };

    const endCursorPan = (e?: PointerEvent) => {
      const drag = panDrag;
      if (!drag || (e && e.pointerId !== drag.pointerId)) return;
      panDrag = null;
      try {
        dom.releasePointerCapture(drag.pointerId);
      } catch {
        /* Already released. */
      }
    };

    const onOrbitPointerMove = (e: PointerEvent) => {
      const drag = orbitDrag;
      if (drag && e.pointerId === drag.pointerId) {
        e.stopImmediatePropagation();
        const dx = e.clientX - drag.lastX;
        const dy = e.clientY - drag.lastY;
        drag.lastX = e.clientX;
        drag.lastY = e.clientY;
        if (!dx && !dy) return;
        const { deltaAzimuth, deltaElevation } = dragToOrbitAngles(
          dx,
          dy,
          dom.clientHeight,
          1,
          dom.clientWidth
        );
        if (drag.free) {
          const next = orbitFreeAroundOffAxisPivot({
            cameraPos: toNavVec(camera.position),
            target: toNavVec(controls.target),
            cameraUp: toNavVec(camera.up),
            pivot: toNavVec(drag.pivot),
            deltaAzimuth,
            deltaElevation,
          });
          camera.position.set(next.cameraPos.x, next.cameraPos.y, next.cameraPos.z);
          controls.target.set(next.target.x, next.target.y, next.target.z);
          camera.up.set(next.cameraUp.x, next.cameraUp.y, next.cameraUp.z);
          camera.lookAt(controls.target);
          freeOrbitTiltedRef.current = true;
        } else {
          const next = orbitAroundOffAxisPivot({
            cameraPos: toNavVec(camera.position),
            target: toNavVec(controls.target),
            pivot: toNavVec(drag.pivot),
            deltaAzimuth,
            deltaElevation,
            minPolar: controls.minPolarAngle,
            maxPolar: controls.maxPolarAngle,
          });
          camera.position.set(next.cameraPos.x, next.cameraPos.y, next.cameraPos.z);
          controls.target.set(next.target.x, next.target.y, next.target.z);
          camera.up.set(0, 1, 0);
          freeOrbitTiltedRef.current = false;
          controls.update();
        }
        needsRenderRef.current = true;
        return;
      }

      const pan = panDrag;
      if (!pan || e.pointerId !== pan.pointerId) return;
      if (!pan.active) {
        if (Math.hypot(e.clientX - pan.startX, e.clientY - pan.startY) <= 4) {
          return;
        }
        pan.active = true;
        pan.lastX = e.clientX;
        pan.lastY = e.clientY;
        try {
          dom.setPointerCapture(e.pointerId);
        } catch {
          /* Synthetic events cannot be captured. */
        }
      }
      e.stopImmediatePropagation();
      const dx = e.clientX - pan.lastX;
      const dy = e.clientY - pan.lastY;
      pan.lastX = e.clientX;
      pan.lastY = e.clientY;
      if (!dx && !dy) return;
      const next = computeCursorDepthPan({
        cameraPos: toNavVec(camera.position),
        target: toNavVec(controls.target),
        cameraUp: toNavVec(camera.up),
        dx,
        dy,
        viewportHeight: dom.clientHeight,
        fovDeg: camera.fov,
        panDepth: pan.depth,
      });
      camera.position.set(next.cameraPos.x, next.cameraPos.y, next.cameraPos.z);
      controls.target.set(next.target.x, next.target.y, next.target.z);
      if (freeOrbitTiltedRef.current) {
        camera.lookAt(controls.target);
      } else {
        controls.update();
      }
      needsRenderRef.current = true;
    };

    const endPivotOrbit = (e?: PointerEvent) => {
      if (e?.pointerType === "touch") {
        activeTouchIds.delete(e.pointerId);
      }
      endCursorPan(e);
      const drag = orbitDrag;
      if (!drag || (e && e.pointerId !== drag.pointerId)) return;
      orbitDrag = null;
      try {
        dom.releasePointerCapture(drag.pointerId);
      } catch {
        /* Already released. */
      }
      hidePivot();
    };
    const onOrbitBlur = () => {
      activeTouchIds.clear();
      endPivotOrbit();
    };

    const onPointerDownCapture = (e: PointerEvent) => {
      setContextMenu((prev) => (prev ? null : prev));
      if (cameraAnimRef.current) {
        cameraAnimRef.current = null;
      }

      if (e.pointerType === "touch") {
        activeTouchIds.add(e.pointerId);
        if (activeTouchIds.size > 1) {
          endPivotOrbit();
          return;
        }
      }

      if (e.button === 0) {
        leftDownPosRef.current = { x: e.clientX, y: e.clientY };
        const nav = navInteractionRef.current;
        if (!nav.placing && !nav.measureOn) {
          if (e.ctrlKey && (nav.navMode === "orbit" || nav.navMode === "freeOrbit")) {
            const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
            if (hit) {
              pinnedPivotRef.current = hit.point.clone();
              setHasPinnedPivot(true);
              showPivotAt(hit.point, true);
            } else {
              clearPinnedPivotRef.current();
            }
            e.preventDefault();
            e.stopImmediatePropagation();
            return;
          }
          if (nav.navMode === "orbit") beginPivotOrbit(e, false);
          else if (nav.navMode === "freeOrbit") beginPivotOrbit(e, true);
          else if (nav.navMode === "pan") beginCursorPan(e, true);
        }
        return;
      }

      if (e.button === 1) {
        wheelZoomGoalRef.current = null;
        e.preventDefault();
        const now = performance.now();
        if (now - lastMiddleDownRef.current < 320) {
          lastMiddleDownRef.current = 0;
          e.stopPropagation();
          hidePivot();
          handleZoomExtents();
          return;
        }
        lastMiddleDownRef.current = now;

        // Ctrl + Middle-Click = Sticky Navisworks Pivot (click empty space to clear)
        if (e.ctrlKey) {
          const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
          if (hit) {
            pinnedPivotRef.current = hit.point.clone();
            setHasPinnedPivot(true);
            showPivotAt(hit.point, true);
          } else {
            clearPinnedPivotRef.current();
          }
          e.stopImmediatePropagation();
          return;
        }

        // Shift + Middle = Orbit around pivot; plain Middle = 1:1 cursor-depth pan
        if (e.shiftKey) {
          beginPivotOrbit(e, navInteractionRef.current.navMode === "freeOrbit");
        } else {
          beginCursorPan(e, true);
        }
        return;
      }

      if (e.button === 2) {
        wheelZoomGoalRef.current = null;
        rightDownPosRef.current = { x: e.clientX, y: e.clientY };
        // Shift + Right = Orbit; plain Right = delayed pan (>4px) so right-click still opens context menu
        if (e.shiftKey) {
          beginPivotOrbit(e, navInteractionRef.current.navMode === "freeOrbit");
        } else {
          beginCursorPan(e, false);
        }
      }
    };

    const onMouseDownBlockMiddle = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    const onAuxClick = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    // Depth-aware cursor dolly: uses fast AABB depth + 60fps RAF glide so scroll zoom never stalls or hitches.
    const wheelRay = new THREE.Raycaster();
    const wheelNdc = new THREE.Vector2();
    let wheelDepthCache: { x: number; y: number; at: number; hitDistance: number | null } | null = null;
    const onWheelDolly = (e: WheelEvent) => {
      setContextMenu((prev) => (prev ? null : prev));
      cameraAnimRef.current = null;
      if (!controls.enabled) return;
      e.preventDefault();
      e.stopImmediatePropagation();
      const rect = dom.getBoundingClientRect();
      wheelNdc.set(
        ((e.clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1,
        -((e.clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1,
      );
      wheelRay.setFromCamera(wheelNdc, camera);
      const now = performance.now();
      const cache = wheelDepthCache;
      // Reuse the cached AABB depth across a quick scroll burst at the same cursor neighborhood.
      const hitDistance =
        cache && now - cache.at < 400 && Math.hypot(e.clientX - cache.x, e.clientY - cache.y) < 14
          ? cache.hitDistance
          : estimateSurfaceDepthAtClient(e.clientX, e.clientY);
      const scaleByMode = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? Math.max(1, dom.clientHeight) : 1;
      const existingGoal = wheelZoomGoalRef.current;
      const next = computeDepthAwareDolly({
        cameraPos: toNavVec(existingGoal ? existingGoal.cameraPos : camera.position),
        target: toNavVec(existingGoal ? existingGoal.target : controls.target),
        cursorRayDir: toNavVec(wheelRay.ray.direction),
        hitDistance,
        wheelDelta: e.deltaY * scaleByMode,
        minTargetDist: NAV_MIN_TARGET_DIST,
      });
      if (existingGoal) {
        existingGoal.cameraPos.set(next.cameraPos.x, next.cameraPos.y, next.cameraPos.z);
        existingGoal.target.set(next.target.x, next.target.y, next.target.z);
      } else {
        wheelZoomGoalRef.current = {
          cameraPos: new THREE.Vector3(next.cameraPos.x, next.cameraPos.y, next.cameraPos.z),
          target: new THREE.Vector3(next.target.x, next.target.y, next.target.z),
          lastFrameMs: now,
        };
      }
      needsRenderRef.current = true;
      wheelDepthCache = {
        x: e.clientX,
        y: e.clientY,
        at: now,
        hitDistance: hitDistance != null ? Math.max(0, hitDistance - next.moveDistance) : null,
      };
    };
    const onContextMenu = (e: MouseEvent) => {
      e.preventDefault();
      hidePivot();

      const downPos = rightDownPosRef.current;
      rightDownPosRef.current = null;
      if (downPos) {
        const moved = Math.hypot(e.clientX - downPos.x, e.clientY - downPos.y);
        if (moved > 5) return;
      }

      const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
      let targetEl = pickedElementRef.current;
      let focusPt = selectedMeshCenterRef.current?.clone() ?? null;
      if (hit) {
        const sel = selectHitObject(hit);
        targetEl = sel.element;
        focusPt = sel.center.clone();
      }

      const rect = container.getBoundingClientRect();
      const menuW = 236;
      const menuH = 310;
      const rawX = e.clientX - rect.left;
      const rawY = e.clientY - rect.top;
      const x = Math.max(8, Math.min(rawX, Math.max(8, rect.width - menuW - 8)));
      const y = Math.max(8, Math.min(rawY, Math.max(8, rect.height - menuH - 8)));

      const targetLabel = targetEl
        ? `#${targetEl.revitElementId ?? targetEl.expressId} · ${targetEl.ifcType}`
        : null;
      const targetElementKey = targetEl ? makeElementKey(targetEl.modelId, targetEl.expressId) : null;

      setContextMenu({
        x,
        y,
        targetLabel,
        targetElementKey,
        focusPoint: focusPt,
      });
    };

    dom.addEventListener("pointerdown", onPointerDownCapture, { capture: true });
    dom.addEventListener("mousedown", onMouseDownBlockMiddle);
    dom.addEventListener("auxclick", onAuxClick);
    dom.addEventListener("wheel", onWheelDolly, { capture: true, passive: false });
    dom.addEventListener("pointermove", onOrbitPointerMove, { capture: true });
    dom.addEventListener("pointerup", endPivotOrbit, { capture: true });
    dom.addEventListener("pointercancel", endPivotOrbit, { capture: true });
    window.addEventListener("blur", onOrbitBlur);
    dom.addEventListener("contextmenu", onContextMenu);
    window.addEventListener("pointerup", hidePivot);
    window.addEventListener("blur", hidePivot);

    // Orbit pivot marker: orange core with a sky-blue halo at the real pivot (never moves the camera).
    const pivotSphere = new THREE.Mesh(
      new THREE.SphereGeometry(0.16, 16, 16),
      new THREE.MeshBasicMaterial({ color: 0xea580c, depthTest: false })
    );
    pivotSphere.renderOrder = 999;
    const pivotHalo = new THREE.Mesh(
      new THREE.SphereGeometry(0.3, 20, 20),
      new THREE.MeshBasicMaterial({ color: 0x0ea5e9, transparent: true, opacity: 0.28, depthTest: false, depthWrite: false })
    );
    pivotHalo.renderOrder = 998;
    pivotSphere.add(pivotHalo);
    pivotSphere.visible = false;
    scene.add(pivotSphere);
    pivotMarkerRef.current = pivotSphere;

    // Lighting + Reference CAD Grid
    const hemi = new THREE.HemisphereLight(0xffffff, 0x94a3b8, 1.05);
    scene.add(hemi);
    const dir1 = new THREE.DirectionalLight(0xffffff, 0.9);
    dir1.position.set(30, 45, 25);
    scene.add(dir1);
    const dir2 = new THREE.DirectionalLight(0xe2e8f0, 0.45);
    dir2.position.set(-25, 20, -30);
    scene.add(dir2);

    const modelsRoot = new THREE.Group();
    scene.add(modelsRoot);
    modelsRootRef.current = modelsRoot;
    sceneSessionIdRef.current += 1;
    setSceneReady(true);

    const gridLinesGroup = new THREE.Group();
    gridLinesGroup.name = "ifc-grid-lines";
    scene.add(gridLinesGroup);
    gridLinesGroupRef.current = gridLinesGroup;

    const measureGroup = new THREE.Group();
    scene.add(measureGroup);
    measureGroupRef.current = measureGroup;

    const highlightGroup = new THREE.Group();
    highlightGroup.name = "bim-highlight-overlay";
    scene.add(highlightGroup);
    highlightGroupRef.current = highlightGroup;

    const ghostMat = new THREE.MeshLambertMaterial({
      color: 0xcbd5e1,
      transparent: true,
      opacity: 0.14,
      depthWrite: false,
    });
    ghostMatRef.current = ghostMat;

    const highlightMat = new THREE.MeshLambertMaterial({
      color: 0x0f6cbd,
      emissive: 0x0b5aa0,
      emissiveIntensity: 0.42,
      side: THREE.DoubleSide,
      polygonOffset: true,
      polygonOffsetFactor: -2,
      polygonOffsetUnits: -2,
    });
    highlightMatRef.current = highlightMat;

    const clashSideAMat = new THREE.MeshLambertMaterial({
      color: 0xdc2626,
      emissive: 0x991b1b,
      emissiveIntensity: 0.38,
      side: THREE.DoubleSide,
      polygonOffset: true,
      polygonOffsetFactor: -1,
      polygonOffsetUnits: -1,
    });
    clashSideAMatRef.current = clashSideAMat;

    const clashSideBMat = new THREE.MeshLambertMaterial({
      color: 0x16a34a,
      emissive: 0x14532d,
      emissiveIntensity: 0.38,
      side: THREE.DoubleSide,
      polygonOffset: true,
      polygonOffsetFactor: -1,
      polygonOffsetUnits: -1,
    });
    clashSideBMatRef.current = clashSideBMat;

    const clashMarkerGroup = new THREE.Group();
    clashMarkerGroup.name = "bim-clash-marker";
    clashMarkerGroup.visible = false;

    const clashBillboardGroup = new THREE.Group();
    const clashHaloGeom = new THREE.RingGeometry(CLASH_MARKER_HALO_INNER, CLASH_MARKER_HALO_OUTER, 32);
    const clashHaloMat = new THREE.MeshBasicMaterial({
      color: 0xf59e0b,
      transparent: true,
      opacity: 0.24,
      side: THREE.DoubleSide,
      depthTest: false,
      depthWrite: false,
    });
    const clashHaloMesh = new THREE.Mesh(clashHaloGeom, clashHaloMat);
    clashHaloMesh.renderOrder = 5;

    const clashRingGeom = new THREE.RingGeometry(CLASH_MARKER_RING_INNER, CLASH_MARKER_RING_OUTER, 32);
    const clashRingMat = new THREE.MeshBasicMaterial({
      color: 0xd97706,
      transparent: true,
      opacity: 0.92,
      side: THREE.DoubleSide,
      depthTest: false,
      depthWrite: false,
    });
    const clashRingMesh = new THREE.Mesh(clashRingGeom, clashRingMat);
    clashRingMesh.renderOrder = 7;

    clashBillboardGroup.add(clashHaloMesh, clashRingMesh);

    const clashCrosshairGeom = new THREE.BufferGeometry();
    clashCrosshairGeom.setAttribute(
      "position",
      new THREE.BufferAttribute(buildClashCrosshairVertices(), 3)
    );
    const clashCrosshairMat = new THREE.LineBasicMaterial({
      color: 0xf59e0b,
      transparent: true,
      opacity: 0.9,
      depthTest: false,
      depthWrite: false,
    });
    const clashCrosshairLines = new THREE.LineSegments(clashCrosshairGeom, clashCrosshairMat);
    clashCrosshairLines.renderOrder = 6;

    const clashCoreGeom = new THREE.SphereGeometry(CLASH_MARKER_CORE_RADIUS, 12, 10);
    const clashCoreMat = new THREE.MeshBasicMaterial({
      color: 0xf59e0b,
      transparent: true,
      opacity: 0.48,
      depthTest: false,
      depthWrite: false,
    });
    const clashCoreMesh = new THREE.Mesh(clashCoreGeom, clashCoreMat);
    clashCoreMesh.renderOrder = 8;

    clashMarkerGroup.add(clashBillboardGroup, clashCrosshairLines, clashCoreMesh);
    scene.add(clashMarkerGroup);
    clashMarkerRef.current = {
      group: clashMarkerGroup,
      billboardGroup: clashBillboardGroup,
      ringMat: clashRingMat,
      haloMat: clashHaloMat,
      crosshairMat: clashCrosshairMat,
      coreMat: clashCoreMat,
      geometries: [clashHaloGeom, clashRingGeom, clashCrosshairGeom, clashCoreGeom],
    };

    const previewPinGeom = new THREE.SphereGeometry(0.14, 16, 16);
    const previewPinMat = new THREE.MeshBasicMaterial({
      color: 0x0369a1,
      depthTest: false,
      transparent: true,
      opacity: 0.92,
    });
    const previewPinMesh = new THREE.Mesh(previewPinGeom, previewPinMat);
    previewPinMesh.name = "bim-pin-preview";
    previewPinMesh.renderOrder = 6;
    previewPinMesh.visible = false;
    scene.add(previewPinMesh);
    previewPinMeshRef.current = previewPinMesh;

    setElementIndex([]);
    needsRenderRef.current = true;

    let lastResizeW = Math.max(1, container.clientWidth);
    let lastResizeH = Math.max(1, container.clientHeight);
    const resize = () => {
      mountRectRef.current = null;
      if (!viewportActiveRef.current || !container.clientWidth || !container.clientHeight) return;
      const w = Math.max(1, container.clientWidth);
      const h = Math.max(1, container.clientHeight);
      if (w === lastResizeW && h === lastResizeH) return;
      lastResizeW = w;
      lastResizeH = h;
      camera.aspect = w / h;
      camera.updateProjectionMatrix();
      renderer.setSize(w, h);
      if (!webglContextLostRef.current) {
        camera.updateMatrixWorld();
        if (viewCubeTransformRef.current) {
          viewCubeTransformRef.current.style.transform = threeMatrixInverseToCss3d(
            camera.matrixWorldInverse.elements
          );
        }
        renderer.render(scene, camera);
        projectPinsToScreen();
        needsRenderRef.current = false;
      } else {
        needsRenderRef.current = true;
      }
    };
    const resizeObserver = new ResizeObserver(resize);
    resizeObserver.observe(container);

    const walkForward = new THREE.Vector3();
    const walkRight = new THREE.Vector3();
    const walkUp = new THREE.Vector3(0, 1, 0);
    const moveVec = new THREE.Vector3();

    const animate = () => {
      if (!viewportActiveRef.current) {
        animRef.current = 0;
        return;
      }
      animRef.current = requestAnimationFrame(animate);

      const anim = cameraAnimRef.current;
      let animActive = false;
      if (anim) {
        animActive = true;
        const elapsed = performance.now() - anim.startTime;
        const t = Math.min(1, elapsed / anim.durationMs);
        const eased = 1 - Math.pow(1 - t, 3);
        const theta = anim.startTheta + (anim.endTheta - anim.startTheta) * eased;
        const phi = anim.startPhi + (anim.endPhi - anim.startPhi) * eased;
        const sph = new THREE.Spherical(anim.dist, phi, theta);
        const offset = new THREE.Vector3().setFromSpherical(sph);
        controls.enableDamping = false;
        camera.position.copy(controls.target).add(offset);
        if (t >= 1) {
          cameraAnimRef.current = null;
        }
      }

      // Navisworks Walk / Fly via WASD / QE / Arrow Keys
      const keys = pressedKeysRef.current;
      let walked = false;
      if (keys.size > 0) {
        cameraAnimRef.current = null;
        wheelZoomGoalRef.current = null;
        const speed = 0.16;
        camera.getWorldDirection(walkForward);
        walkForward.y = 0;
        if (walkForward.lengthSq() > 1e-6) {
          walkForward.normalize();
        } else {
          walkForward.set(0, 0, -1);
        }
        walkRight.crossVectors(walkForward, walkUp).normalize();

        moveVec.set(0, 0, 0);
        if (keys.has("KeyW") || keys.has("ArrowUp")) moveVec.addScaledVector(walkForward, speed);
        if (keys.has("KeyS") || keys.has("ArrowDown")) moveVec.addScaledVector(walkForward, -speed);
        if (keys.has("KeyD") || keys.has("ArrowRight")) moveVec.addScaledVector(walkRight, speed);
        if (keys.has("KeyA") || keys.has("ArrowLeft")) moveVec.addScaledVector(walkRight, -speed);
        if (keys.has("KeyE") || keys.has("PageUp")) moveVec.y += speed;
        if (keys.has("KeyQ") || keys.has("PageDown")) moveVec.y -= speed;

        if (moveVec.lengthSq() > 0) {
          camera.position.add(moveVec);
          controls.target.add(moveVec);
          walked = true;
        }
      }

      let zoomGlideActive = false;
      const zoomGoal = wheelZoomGoalRef.current;
      if (zoomGoal) {
        zoomGlideActive = true;
        const now = performance.now();
        const dtMs = now - zoomGoal.lastFrameMs;
        zoomGoal.lastFrameMs = now;
        const step = stepSmoothZoomGlide({
          cameraPos: toNavVec(camera.position),
          target: toNavVec(controls.target),
          goalCameraPos: toNavVec(zoomGoal.cameraPos),
          goalTarget: toNavVec(zoomGoal.target),
          dtMs,
          halfLifeMs: 38,
        });
        camera.position.set(step.cameraPos.x, step.cameraPos.y, step.cameraPos.z);
        controls.target.set(step.target.x, step.target.y, step.target.z);
        if (step.done) {
          wheelZoomGoalRef.current = null;
        }
      }

      let ctrlMoved = false;
      if (freeOrbitTiltedRef.current) {
        camera.lookAt(controls.target);
      } else {
        ctrlMoved = controls.update();
      }
      if (!needsRenderRef.current && !animActive && !walked && !zoomGlideActive && !ctrlMoved) {
        return;
      }
      needsRenderRef.current = false;

      if (pivotMarkerRef.current?.visible) {
        const dist = camera.position.distanceTo(pivotMarkerRef.current.position);
        const s = Math.max(0.5, Math.min(4.0, dist * 0.065));
        pivotMarkerRef.current.scale.setScalar(s);
      }
      if (previewPinMeshRef.current?.visible) {
        const dist = camera.position.distanceTo(previewPinMeshRef.current.position);
        const s = Math.max(0.45, Math.min(3.5, dist * 0.045));
        previewPinMeshRef.current.scale.setScalar(s);
      }
      if (clashMarkerRef.current?.group.visible) {
        syncClashMarkerTransform(clashMarkerRef.current, camera);
      }

      if (webglContextLostRef.current) {
        return;
      }
      camera.updateMatrixWorld();
      if (viewCubeTransformRef.current) {
        viewCubeTransformRef.current.style.transform = threeMatrixInverseToCss3d(
          camera.matrixWorldInverse.elements
        );
      }
      renderer.render(scene, camera);
      projectPinsToScreen();
    };
    resumeViewportRef.current = () => {
      resize();
      needsRenderRef.current = true;
      if (!animRef.current) animate();
    };
    resumeViewportRef.current();

    return () => {
      sceneSessionIdRef.current += 1;
      modelLoadQueueRunningRef.current = false;
      setSceneReady(false);
      restoredModelIdsRef.current.clear();
      failedModelIdsRef.current.clear();
      setLoadingModelId(null);
      setLoadingMsg("");
      setFailedModelIds([]);
      sceneAnchorRef.current = { x: 0, y: 0, z: 0 };
      cancelAnimationFrame(animRef.current);
      animRef.current = 0;
      wheelZoomGoalRef.current = null;
      resumeViewportRef.current = null;
      resizeObserver.disconnect();
      controls.removeEventListener("change", markDirty);
      const sharedMats = new Set<THREE.Material>([
        ghostMat,
        highlightMat,
        clashSideAMat,
        clashSideBMat,
      ]);
      clearAndDisposeGroup(highlightGroup, sharedMats);
      clearAndDisposeGroup(measureGroup, sharedMats);
      clearAndDisposeGroup(gridLinesGroup, sharedMats);
      clearAndDisposeGroup(modelsRoot, sharedMats);
      if (sectionHelperRef.current) {
        scene.remove(sectionHelperRef.current);
        sectionHelperRef.current.dispose();
        sectionHelperRef.current = null;
      }
      ghostMat.dispose();
      highlightMat.dispose();
      clashSideAMat.dispose();
      clashSideBMat.dispose();
      if (clashMarkerRef.current) {
        scene.remove(clashMarkerRef.current.group);
        for (const geom of clashMarkerRef.current.geometries) {
          geom.dispose();
        }
        clashMarkerRef.current.ringMat.dispose();
        clashMarkerRef.current.haloMat.dispose();
        clashMarkerRef.current.crosshairMat.dispose();
        clashMarkerRef.current.coreMat.dispose();
        clashMarkerRef.current = null;
      }
      for (const marker of [pivotSphere, pivotHalo]) {
        marker.geometry.dispose();
        (marker.material as THREE.Material).dispose();
      }
      if (previewPinMeshRef.current) {
        scene.remove(previewPinMeshRef.current);
        previewPinMeshRef.current.geometry.dispose();
        (previewPinMeshRef.current.material as THREE.Material).dispose();
        previewPinMeshRef.current = null;
      }
      if (sectionFaceHighlightRef.current) {
        scene.remove(sectionFaceHighlightRef.current);
        sectionFaceHighlightRef.current.geometry.dispose();
        (sectionFaceHighlightRef.current.material as THREE.Material).dispose();
        sectionFaceHighlightRef.current = null;
      }
      ghostMatRef.current = null;
      highlightMatRef.current = null;
      clashSideAMatRef.current = null;
      clashSideBMatRef.current = null;
      highlightGroupRef.current = null;
      measureGroupRef.current = null;
      gridLinesGroupRef.current = null;
      modelsRootRef.current = null;
      dom.removeEventListener("webglcontextlost", onWebglContextLost);
      dom.removeEventListener("webglcontextrestored", onWebglContextRestored);
      dom.removeEventListener("pointerdown", onPointerDownCapture, { capture: true });
      dom.removeEventListener("mousedown", onMouseDownBlockMiddle);
      dom.removeEventListener("auxclick", onAuxClick);
      dom.removeEventListener("wheel", onWheelDolly, { capture: true });
      dom.removeEventListener("pointermove", onOrbitPointerMove, { capture: true });
      dom.removeEventListener("pointerup", endPivotOrbit, { capture: true });
      dom.removeEventListener("pointercancel", endPivotOrbit, { capture: true });
      window.removeEventListener("blur", onOrbitBlur);
      dom.removeEventListener("contextmenu", onContextMenu);
      window.removeEventListener("pointerup", hidePivot);
      window.removeEventListener("blur", hidePivot);
      controls.dispose();
      renderer.dispose();
      renderer.forceContextLoss();
      if (renderer.domElement.parentNode === container) {
        container.removeChild(renderer.domElement);
      }
    };
  }, [sceneReloadNonce, projectPinsToScreen, raycastSurfaceAtClient, estimateSurfaceDepthAtClient, handleZoomExtents, selectHitObject]);

  useEffect(() => {
    viewportActiveRef.current = isActive;
    if (!isActive) {
      pausedAtRef.current = performance.now();
      pressedKeysRef.current.clear();
      cancelAnimationFrame(animRef.current);
      animRef.current = 0;
      return;
    }

    const animation = cameraAnimRef.current;
    if (animation && pausedAtRef.current !== null) {
      animation.startTime += Math.max(0, performance.now() - Math.max(pausedAtRef.current, animation.startTime));
    }
    pausedAtRef.current = null;
    resumeViewportRef.current?.();
  }, [isActive]);

  // Dismiss context menu when clicking outside the menu container
  useEffect(() => {
    if (!contextMenu) return;
    const onOutsidePointerDown = (e: PointerEvent) => {
      if (contextMenuElRef.current && contextMenuElRef.current.contains(e.target as Node)) {
        return;
      }
      setContextMenu(null);
    };
    window.addEventListener("pointerdown", onOutsidePointerDown);
    return () => window.removeEventListener("pointerdown", onOutsidePointerDown);
  }, [contextMenu]);

  // Navisworks keyboard navigation (WASD/QE/Arrows Walk, Home Fit, B Section Box, I Isolate, M Measure, Esc Reset)
  useEffect(() => {
    const WALK_CODES = new Set([
      "KeyW",
      "KeyA",
      "KeyS",
      "KeyD",
      "KeyQ",
      "KeyE",
      "ArrowUp",
      "ArrowDown",
      "ArrowLeft",
      "ArrowRight",
      "PageUp",
      "PageDown",
    ]);

    const onKeyDown = (e: KeyboardEvent) => {
      if (!viewportActiveRef.current) return;
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === "INPUT" ||
          target.tagName === "TEXTAREA" ||
          target.tagName === "SELECT" ||
          target.isContentEditable)
      ) {
        return;
      }

      if (WALK_CODES.has(e.code)) {
        if (e.code.startsWith("Arrow") || e.code.startsWith("Page")) e.preventDefault();
        pressedKeysRef.current.add(e.code);
        return;
      }

      if (e.key === "Home") {
        e.preventDefault();
        handleZoomExtents();
        return;
      }

      if (e.key === "Escape") {
        if (contextMenuRef.current) {
          setContextMenu(null);
          return;
        }
        if (measureToolRef.current !== "off") {
          clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
          setMeasurePts([]);
          setMeasureDistM(null);
          setMeasureTool("off");
          hideLiveSpotOverlay();
          return;
        }
        handleResetView();
        return;
      }

      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const keyLower = e.key.toLowerCase();
      if (keyLower === "b") {
        const cur = sectionBoxModeRef.current;
        activateSectionBoxRef.current(cur === "off" ? "3m" : "off");
      } else if (keyLower === "f") {
        handleFocusIssueRef.current();
      } else if (keyLower === "h") {
        setHighlightClashOn((v) => !v);
      } else if (keyLower === "i") {
        setIsolateMode((m) => (m === "off" ? "dim" : "off"));
      } else if (keyLower === "m") {
        lastMeasureToolRef.current = "distance";
        setMeasureTool((prev) => {
          if (prev === "distance") {
            clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
            setMeasurePts([]);
            setMeasureDistM(null);
            return "off";
          }
          hideLiveSpotOverlay();
          return "distance";
        });
      }
    };

    const onKeyUp = (e: KeyboardEvent) => {
      pressedKeysRef.current.delete(e.code);
    };
    const onBlur = () => {
      pressedKeysRef.current.clear();
    };

    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
    };
  }, [handleZoomExtents, handleResetView]);

  // Sync Layer Visibility, Isolate/X-Ray, and 6-Plane Section Box
  useEffect(() => {
    const modelsRoot = modelsRootRef.current;
    const scene = sceneRef.current;
    const renderer = rendererRef.current;
    if (!modelsRoot || !scene || !renderer) return;

    const modelVis = new Map(federatedModels.map((m) => [m.id, m.visible]));
    for (const group of modelsRoot.children) {
      if (group instanceof THREE.Group) {
        if (modelVis.has(group.name)) {
          group.visible = modelVis.get(group.name) !== false;
        }
        alignModelOrigin(group, federatedModels.find(model => model.id === group.name), originOffset, sceneAnchorRef.current);
      }
    }
    const hiddenSet = new Set(hiddenElementKeys);
    const refs = selectedIssue?.elementRefs ?? [];
    const modelNames = new Map(federatedModels.map(model => [model.id, model.name]));
    const allLoadedModelNames = Array.from(modelNames.values());
    const hasExplicitSideB = refs.some(ref => classifyElementRefSide(ref.role) === "sideB");
    const leadModelKey = normalizeModelKey(refs.find(ref => ref.model)?.model);
    const matchesRef = (entry: { expressId?: number; revitElementId?: string; globalId?: string; name?: string }, modelId?: string) =>
      refs.find(ref => issueRefMatchesIfcElement(ref, entry, modelNames.get(modelId ?? "") ?? "", allLoadedModelNames));
    const sideForRef = (ref: typeof refs[number]) => {
      const refModelKey = normalizeModelKey(ref.model);
      return !hasExplicitSideB && leadModelKey && refModelKey && refModelKey !== leadModelKey
        ? "sideB"
        : classifyElementRefSide(ref.role);
    };

    // Build Section Box 6 Planes if active
    let activePlanes: THREE.Plane[] = [];
    if (sectionHelperRef.current) {
      scene.remove(sectionHelperRef.current);
      sectionHelperRef.current.dispose();
      sectionHelperRef.current = null;
    }
    if (sectionFaceHighlightRef.current) {
      scene.remove(sectionFaceHighlightRef.current);
      sectionFaceHighlightRef.current.geometry.dispose();
      (sectionFaceHighlightRef.current.material as THREE.Material).dispose();
      sectionFaceHighlightRef.current = null;
    }

    if (sectionBoxOn) {
      let halfX = sectionBoxMode === "1.5m" ? 1.5 : sectionBoxMode === "5m" ? 5.0 : sectionBoxMode === "building" ? 12.0 : 3.0;
      let halfY = sectionBoxMode === "1.5m" ? 1.5 : sectionBoxMode === "5m" ? 4.2 : sectionBoxMode === "building" ? 8.0 : 2.8;
      let halfZ = halfX;
      let cx = 11;
      let cy = 2.5;
      let cz = -8;
      let fittedBox: THREE.Box3 | null = null;

      if (sectionBoxMode === "building" && modelsRootRef.current) {
        const buildingBox = computeRobustBounds(modelsRootRef.current);
        if (!buildingBox.isEmpty()) {
          buildingBox.expandByScalar(SECTION_BOX_BUILDING_MARGIN_M);
          fittedBox = buildingBox;
        }
      } else if (
        sectionBoxMode === "fit" &&
        sectionBoxAnchor.kind === "issue" &&
        selectedIssue &&
        selectedIssue.elementRefs.length > 0 &&
        modelsRootRef.current
      ) {

        const elemBox = new THREE.Box3();
        modelsRootRef.current.traverse((obj) => {
          if (!(obj instanceof THREE.Mesh) || !obj.visible) return;
          const ud = obj.userData as {
            isBatched?: boolean;
            expressId?: number;
            revitElementId?: string;
            elementRanges?: BatchedElementRange[];
          };
          if (ud.isBatched && ud.elementRanges) {
            for (const r of ud.elementRanges) {
              if (matchesRef(r, obj.userData.modelId)) {
                elemBox.union(worldElementBounds(obj, r));
              }
            }
          } else if (matchesRef(ud, obj.userData.modelId)) {
            elemBox.expandByObject(obj);
          }
        });
        if (!elemBox.isEmpty()) {
          elemBox.expandByScalar(0.6);
          fittedBox = elemBox;
        }
      }

      if (!fittedBox) {
        const issuePinScenePoint =
          selectedIssue?.pinMetersX != null && selectedIssue?.pinMetersY != null
            ? toScenePoint(
                {
                  x: selectedIssue.pinMetersX,
                  y: selectedIssue.pinMetersY,
                  z: selectedIssue.pinMetersZ ?? 2.5,
                },
                originOffset
              )
            : null;

        const resolvedCenter = resolveSectionBoxCenter({
          anchor: sectionBoxAnchor,
          issuePinScenePoint,
          fallbackCenter: { x: cx, y: cy, z: cz },
        });
        cx = resolvedCenter.x;
        cy = resolvedCenter.y;
        cz = resolvedCenter.z;

        if (
          sectionBoxAnchor.kind === "issue" &&
          !issuePinScenePoint &&
          activeRoomCutId &&
          selectedRoom &&
          sectionBoxMode === "3m"
        ) {
          halfX = 5.0;
          halfZ = 5.0;
        }
      }

      if (activeClashHighlight?.row.pointMeters && sectionBoxMode !== "building") {
        const center=toScenePoint(activeClashHighlight.row.pointMeters,originOffset);
        cx=center.x;cy=center.y;cz=center.z;fittedBox=null;
      }
      const rawBaseBox =
        fittedBox ??
        new THREE.Box3(
          new THREE.Vector3(cx - halfX, cy - halfY, cz - halfZ),
          new THREE.Vector3(cx + halfX, cy + halfY, cz + halfZ)
        );
      const baseBounds: BoxBounds3 = sectionBoxMode === "pose" && sectionBoxAnchor.kind === "bounds" ? sectionBoxAnchor.bounds : {
        min: { x: rawBaseBox.min.x, y: rawBaseBox.min.y, z: rawBaseBox.min.z },
        max: { x: rawBaseBox.max.x, y: rawBaseBox.max.y, z: rawBaseBox.max.z },
      };
      sectionBaseBoxRef.current = baseBounds;
      setSectionBaseBox(baseBounds);

      const effectiveBounds = applySectionBoxOffsets(baseBounds, sectionBoxOffsetsRef.current, undefined, sectionBoxMode === "pose");
      activeSectionBoxRef.current = effectiveBounds;
      const box = new THREE.Box3(
        new THREE.Vector3(effectiveBounds.min.x, effectiveBounds.min.y, effectiveBounds.min.z),
        new THREE.Vector3(effectiveBounds.max.x, effectiveBounds.max.y, effectiveBounds.max.z)
      );
      activePlanes = [
        new THREE.Plane(new THREE.Vector3(1, 0, 0), -box.min.x),
        new THREE.Plane(new THREE.Vector3(-1, 0, 0), box.max.x),
        new THREE.Plane(new THREE.Vector3(0, 1, 0), -box.min.y),
        new THREE.Plane(new THREE.Vector3(0, -1, 0), box.max.y),
        new THREE.Plane(new THREE.Vector3(0, 0, 1), -box.min.z),
        new THREE.Plane(new THREE.Vector3(0, 0, -1), box.max.z),
      ];
      const helper = new THREE.Box3Helper(box, 0x0f6cbd);
      scene.add(helper);
      sectionHelperRef.current = helper;

      const highlightFaceMesh = new THREE.Mesh(
        new THREE.PlaneGeometry(1, 1),
        new THREE.MeshBasicMaterial({
          color: 0x0369a1,
          transparent: true,
          opacity: 0.16,
          side: THREE.DoubleSide,
          depthWrite: false,
        })
      );
      highlightFaceMesh.renderOrder = 3;
      highlightFaceMesh.visible = false;
      scene.add(highlightFaceMesh);
      sectionFaceHighlightRef.current = highlightFaceMesh;
    } else {
      sectionBaseBoxRef.current = null;
      activeSectionBoxRef.current = null;
      setSectionBaseBox(null);
    }
    clipPlanesRef.current = activePlanes;

    const ghostMat = ghostMatRef.current;
    const highlightMat = highlightMatRef.current;
    const clashSideAMat = clashSideAMatRef.current;
    const clashSideBMat = clashSideBMatRef.current;
    if (ghostMat) {
      syncMaterialClippingPlanes(ghostMat, activePlanes);
    }
    if (highlightMat) {
      syncMaterialClippingPlanes(highlightMat, activePlanes);
    }
    if (clashSideAMat) {
      syncMaterialClippingPlanes(clashSideAMat, activePlanes);
    }
    if (clashSideBMat) {
      syncMaterialClippingPlanes(clashSideBMat, activePlanes);
    }

    const highlightGroup = highlightGroupRef.current;
    if (highlightGroup) {
      for (const child of highlightGroup.children) {
        if (child instanceof THREE.Mesh) {
          child.geometry.dispose();
        }
      }
      highlightGroup.clear();
    }

    const hiddenByModel = new Map<string, Set<number>>();
    for (const hk of hiddenSet) {
      const colonIdx = hk.lastIndexOf(":");
      if (colonIdx <= 0) continue;
      const mid = hk.slice(0, colonIdx);
      const eid = Number(hk.slice(colonIdx + 1));
      if (!Number.isFinite(eid)) continue;
      let s = hiddenByModel.get(mid);
      if (!s) {
        s = new Set<number>();
        hiddenByModel.set(mid, s);
      }
      s.add(eid);
    }

    const hasIsolateTarget = !activeClashHighlight && isolateOn && (refs.length > 0 || Boolean(pickedElement));
    const shouldRenderHighlight =
      Boolean(pickedElement) || (refs.length > 0 && (highlightClashOn || hasIsolateTarget));

    const addOverlayForIds = (
      source: THREE.Mesh,
      origIndices: Uint32Array,
      elementRanges: BatchedElementRange[],
      idsSet: Set<number>,
      mat: THREE.MeshLambertMaterial
    ) => {
      if (!highlightGroup || idsSet.size === 0) return;
      const sliceIdx = extractElementSliceIndices(origIndices, elementRanges, idsSet);
      if (sliceIdx.length === 0) return;
      const posAttr = source.geometry.getAttribute("position") as THREE.BufferAttribute;
      const normAttr = source.geometry.getAttribute("normal") as THREE.BufferAttribute;
      const { positions, normals } = buildStandaloneOverlayArrays(
        posAttr.array as Float32Array,
        normAttr.array as Float32Array,
        sliceIdx
      );
      const ovGeom = new THREE.BufferGeometry();
      ovGeom.setAttribute("position", new THREE.BufferAttribute(positions, 3));
      ovGeom.setAttribute("normal", new THREE.BufferAttribute(normals, 3));
      ovGeom.applyMatrix4(source.matrixWorld);
      const ovMesh = new THREE.Mesh(ovGeom, mat);
      ovMesh.renderOrder = 2;
      highlightGroup.add(ovMesh);
    };

    modelsRoot.traverse((obj) => {
      if (!(obj instanceof THREE.Mesh)) return;
      const ud = obj.userData as {
        isBatched?: boolean;
        modelId?: string;
        discipline?: string;
        expressId?: number;
        revitElementId?: string;
        origMaterial?: THREE.Material;
        origIndices?: Uint32Array;
        elementRanges?: BatchedElementRange[];
        lastHiddenKey?: string;
      };
      const modOk = ud.modelId && modelVis.has(ud.modelId) ? modelVis.get(ud.modelId) !== false : true;

      if (ud.isBatched && ud.origIndices && ud.elementRanges) {
        const hiddenForModel = hiddenByModel.get(ud.modelId || "") ?? new Set<number>();
        const sideIds = [new Set<number>(),new Set<number>()];
        if(activeClashHighlight){
          const {row,showItem1,showItem2,hideOther}=activeClashHighlight;
          const modelName=federatedModels.find(m=>m.id===ud.modelId)?.name ?? "";
          const members=activeClashHighlight.members ?? [row];
          const sideKeys = [new Set<string>(), new Set<string>()];
          const sideElements = [new Set<string>(), new Set<string>()];
          for (const member of members) member.sides.slice(0, 2).forEach((side, i) => {
            sideKeys[i].add(side.key);
            const candidateModels = side.idKind === "ifcExpress" && side.model
              ? [...allLoadedModelNames, side.model] : allLoadedModelNames;
            if (side.elementId && clashModelMatches(side.model, modelName, candidateModels)) {
              sideElements[i].add(`${side.idKind ?? "revit"}:${side.ifcGlobalId && side.idKind === "ifcExpress" ? side.ifcGlobalId : side.elementId}`);
            }
          });
          for (const r of ud.elementRanges) {
            const key = makeElementKey(ud.modelId, r.expressId) ?? "";
            const revitId = r.revitElementId?.trim() || /:(\d+)$/.exec(r.name)?.[1];
            const index = sideKeys.findIndex((keys, i) => keys.has(key) ||
              sideElements[i].has(`revit:${revitId}`) ||
              sideElements[i].has(`ifcExpress:${r.expressId}`) ||
              (r.globalId && sideElements[i].has(`ifcExpress:${r.globalId}`)));
            if(index>=0 && index<2) sideIds[index].add(r.expressId);
            if((index===0 && !showItem1)||(index===1 && !showItem2)||(index<0 && hideOther))hiddenForModel.add(r.expressId);
          }
        }
        const hiddenKey = hiddenForModel.size === 0 ? "" : Array.from(hiddenForModel).sort((a, b) => a - b).join(",");
        if (ud.lastHiddenKey !== hiddenKey) {
          ud.lastHiddenKey = hiddenKey;
          let offset=0;
          obj.userData.pickRanges=hiddenForModel.size ? ud.elementRanges.filter(r=>!hiddenForModel.has(r.expressId)).map(r=>{
            const visible={...r,indexStart:offset};offset+=r.indexCount;return visible;
          }) : ud.elementRanges;
          const filtered = buildFilteredIndices(ud.origIndices, ud.elementRanges, hiddenForModel);
          obj.geometry.setIndex(new THREE.BufferAttribute(filtered, 1));
        }

        const baseVisible = modOk;
        obj.visible = baseVisible && !(hasIsolateTarget && isolateMode === "hide");

        const origMat = ud.origMaterial;
        if (origMat instanceof THREE.MeshStandardMaterial || origMat instanceof THREE.MeshLambertMaterial) {
          syncMaterialClippingPlanes(origMat, activePlanes);
        }
        obj.material =
          hasIsolateTarget && isolateMode === "dim" && ghostMat ? ghostMat : origMat ?? obj.material;

        if(activeClashHighlight){
          if(activeClashHighlight.dimOther && ghostMat) obj.material=ghostMat;
          if(baseVisible && clashSideAMat && activeClashHighlight.showItem1) addOverlayForIds(obj,ud.origIndices,ud.elementRanges,sideIds[0],clashSideAMat);
          if(baseVisible && clashSideBMat && activeClashHighlight.showItem2) addOverlayForIds(obj,ud.origIndices,ud.elementRanges,sideIds[1],clashSideBMat);
          return;
        }
        // Render lightweight standalone highlight overlay for picked element and Side A (Red) / Side B (Green) clash pairs
        if (baseVisible && highlightGroup && shouldRenderHighlight) {
          const pickedIds = new Set<number>();
          const sideAExpressIds = new Set<number>();
          const sideBExpressIds = new Set<number>();

          for (const r of ud.elementRanges) {
            if (hiddenForModel.has(r.expressId)) continue;
            const isPicked = Boolean(
              pickedElement && pickedElement.expressId === r.expressId && pickedElement.modelId === ud.modelId
            );
            if (isPicked) {
              pickedIds.add(r.expressId);
              continue;
            }
            if (!(highlightClashOn || hasIsolateTarget)) continue;
            const ref = matchesRef(r, ud.modelId);
            if (ref) (sideForRef(ref) === "sideA" ? sideAExpressIds : sideBExpressIds).add(r.expressId);
          }

          if (highlightMat) addOverlayForIds(obj, ud.origIndices, ud.elementRanges, pickedIds, highlightMat);
          if (clashSideAMat) addOverlayForIds(obj, ud.origIndices, ud.elementRanges, sideAExpressIds, clashSideAMat);
          if (clashSideBMat) addOverlayForIds(obj, ud.origIndices, ud.elementRanges, sideBExpressIds, clashSideBMat);
        }
        return;
      }

      const elemKey = makeElementKey(ud.modelId, ud.expressId);
      const notHidden = elemKey ? !hiddenSet.has(elemKey) : true;
      const isPicked = Boolean(
        pickedElement && pickedElement.expressId === ud.expressId && pickedElement.modelId === ud.modelId
      );
      const ref = matchesRef(ud, ud.modelId);
      const isSideA = !!ref && sideForRef(ref) === "sideA";
      const isSideB = !!ref && sideForRef(ref) === "sideB";
      const isTarget = isPicked || isSideA || isSideB;

      obj.visible = modOk && notHidden && (!(hasIsolateTarget && isolateMode === "hide") || isTarget);

      const origMat = ud.origMaterial;
      if (!origMat) return;

      if (origMat instanceof THREE.MeshStandardMaterial || origMat instanceof THREE.MeshLambertMaterial) {
        syncMaterialClippingPlanes(origMat, activePlanes);
      }

      if (isPicked && highlightMat) {
        obj.material = highlightMat;
      } else if ((highlightClashOn || hasIsolateTarget) && isSideA && clashSideAMat) {
        obj.material = clashSideAMat;
      } else if ((highlightClashOn || hasIsolateTarget) && isSideB && clashSideBMat) {
        obj.material = clashSideBMat;
      } else if (hasIsolateTarget && isolateMode === "dim" && ghostMat) {
        obj.material = ghostMat;
      } else {
        obj.material = origMat;
      }
    });
    if (clashMarkerRef.current) {
      if (activeClashHighlight?.row.pointMeters) {
        const cpt = toScenePoint(activeClashHighlight.row.pointMeters, originOffset);
        clashMarkerRef.current.group.position.set(cpt.x, cpt.y, cpt.z);
        clashMarkerRef.current.group.visible = true;
        if (cameraRef.current) {
          syncClashMarkerTransform(clashMarkerRef.current, cameraRef.current);
        }
      } else {
        clashMarkerRef.current.group.visible = false;
      }
    }
    requestRender();
    syncLiveSectionBoxPlanes(
      sectionBaseBoxRef.current,
      sectionBoxOffsetsRef.current,
      draggingSectionFaceRef.current ?? hoveredSectionFaceRef.current
    );
  }, [
    federatedModels,
    hiddenElementKeys,
    activeClashHighlight,
    sectionBoxOn,
    sectionBoxMode,
    sectionBoxAnchor,
    highlightClashOn,
    isolateOn,
    isolateMode,
    selectedIssue,
    pickedElement,
    originOffset,
    activeRoomCutId,
    selectedRoom,
    sceneAnchorVersion,
    modelsMountedVersion,
    toScenePoint,
    computeRobustBounds,
    requestRender,
    syncLiveSectionBoxPlanes,
  ]);

  // Lightweight live sync when 6-direction offsets, hovered face, or 3D handle visibility change
  useEffect(() => {
    if (!sceneReady) return;
    if (!sectionBoxOn) {
      projectSectionHandlesToScreen();
      requestRender();
      return;
    }
    syncLiveSectionBoxPlanes(
      sectionBaseBoxRef.current,
      sectionBoxOffsets,
      draggingSectionFace ?? hoveredSectionFace
    );
    projectSectionHandlesToScreen();
  }, [
    sceneReady,
    sectionBoxOn,
    sectionBoxOffsets,
    hoveredSectionFace,
    draggingSectionFace,
    showSectionHandles,
    syncLiveSectionBoxPlanes,
    projectSectionHandlesToScreen,
    requestRender,
  ]);

  // Render Revit/CAD-style Flat 3D IFC Grid Datum (4-sided flat bubbles + bay & total dimension chains)
  useEffect(() => {
    const grp = gridLinesGroupRef.current;
    if (!grp) return;

    clearAndDisposeGroup(grp, getSharedSceneMaterials());

    if (!show3dGrids || ifcGridAxes.length === 0) {
      requestRender();
      return;
    }

    const lowestStoreyElev = ifcStoreys.length > 0
      ? Math.min(...ifcStoreys.map((s) => s.elevationMeters))
      : 0;
    const yBase = gridElevationOverride ?? lowestStoreyElev;
    const zBim = yBase + 0.05;

    const layout = build3dGridLayout(ifcGridAxes, {
      dimMode: gridDimMode,
      unit: gridDimUnit,
      totalPrefix: isTH ? "รวม" : "TOTAL",
    });
    const R = layout.bubbleRadiusMeters;

    const makeFlatBubbleMesh = (tag: string, posScene: THREE.Vector3) => {
      const canvas = document.createElement("canvas");
      canvas.width = 256;
      canvas.height = 256;
      const ctx = canvas.getContext("2d");
      if (!ctx) return null;

      ctx.clearRect(0, 0, 256, 256);
      ctx.beginPath();
      ctx.arc(128, 128, 108, 0, Math.PI * 2);
      ctx.fillStyle = "rgba(255, 255, 255, 0.97)";
      ctx.fill();
      ctx.lineWidth = 14;
      ctx.strokeStyle = "#0369A1";
      ctx.stroke();

      ctx.beginPath();
      ctx.arc(128, 128, 93, 0, Math.PI * 2);
      ctx.lineWidth = 3;
      ctx.strokeStyle = "#BAE6FD";
      ctx.stroke();

      const label = tag.slice(0, 5);
      const fontSize = label.length >= 4 ? 68 : label.length >= 3 ? 82 : 102;
      ctx.fillStyle = "#075985";
      ctx.font = `700 ${fontSize}px "Plus Jakarta Sans", "Segoe UI", sans-serif`;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(label, 128, 130);

      const tex = new THREE.CanvasTexture(canvas);
      tex.anisotropy = 4;
      const geom = new THREE.PlaneGeometry(R * 2, R * 2);
      geom.rotateX(-Math.PI / 2);
      const mat = new THREE.MeshBasicMaterial({
        map: tex,
        transparent: true,
        side: THREE.DoubleSide,
        depthTest: true,
        depthWrite: false,
        polygonOffset: true,
        polygonOffsetFactor: -1,
        polygonOffsetUnits: -1,
      });
      const mesh = new THREE.Mesh(geom, mat);
      mesh.position.set(posScene.x, posScene.y + 0.015, posScene.z);
      return mesh;
    };

    const makeFlatDimPillMesh = (
      label: string,
      midScene: THREE.Vector3,
      dirX: number,
      dirZ: number,
      maxSpanMeters: number,
      isTotal: boolean
    ) => {
      const canvas = document.createElement("canvas");
      canvas.width = isTotal ? 384 : 256;
      canvas.height = 72;
      const ctx = canvas.getContext("2d");
      if (!ctx) return null;

      ctx.clearRect(0, 0, canvas.width, canvas.height);
      const pad = 4;
      const w = canvas.width - pad * 2;
      const h = canvas.height - pad * 2;
      const rad = 18;
      ctx.beginPath();
      ctx.roundRect(pad, pad, w, h, rad);
      ctx.fillStyle = isTotal ? "#0369A1" : "rgba(255, 255, 255, 0.96)";
      ctx.fill();
      ctx.lineWidth = 4;
      ctx.strokeStyle = "#0369A1";
      ctx.stroke();

      ctx.fillStyle = isTotal ? "#FFFFFF" : "#075985";
      ctx.font = `700 ${isTotal ? 34 : 32}px "JetBrains Mono", Consolas, monospace`;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(label, canvas.width / 2, canvas.height / 2 + 1);

      const tex = new THREE.CanvasTexture(canvas);
      tex.anisotropy = 4;
      const baseH = Math.max(0.58, Math.min(0.95, R * 0.78)) * (isTotal ? 1.12 : 1);
      const idealW = baseH * (canvas.width / canvas.height);
      const maxAllowedW = Math.max(0.65, maxSpanMeters * 0.84);
      const scaleFit = idealW > maxAllowedW ? maxAllowedW / idealW : 1;
      const planeW = idealW * scaleFit;
      const planeH = baseH * scaleFit;

      const geom = new THREE.PlaneGeometry(planeW, planeH);
      geom.rotateX(-Math.PI / 2);
      const mat = new THREE.MeshBasicMaterial({
        map: tex,
        transparent: true,
        side: THREE.DoubleSide,
        depthTest: true,
        depthWrite: false,
        polygonOffset: true,
        polygonOffsetFactor: -2,
        polygonOffsetUnits: -2,
      });
      const mesh = new THREE.Mesh(geom, mat);
      let yaw = -Math.atan2(dirZ, dirX);
      if (yaw > Math.PI / 2) yaw -= Math.PI;
      if (yaw < -Math.PI / 2) yaw += Math.PI;
      mesh.rotation.y = yaw;
      mesh.position.set(midScene.x, midScene.y + (isTotal ? 0.03 : 0.024), midScene.z);
      return mesh;
    };

    const leaderVerts: THREE.Vector3[] = [];
    const dimVerts: THREE.Vector3[] = [];

    for (const ax of layout.lines) {
      const a = toScenePoint({ x: ax.p1.x, y: ax.p1.y, z: zBim }, originOffset);
      const b = toScenePoint({ x: ax.p2.x, y: ax.p2.y, z: zBim }, originOffset);
      const p1 = new THREE.Vector3(a.x, a.y, a.z);
      const p2 = new THREE.Vector3(b.x, b.y, b.z);

      const geom = new THREE.BufferGeometry().setFromPoints([p1, p2]);
      const mat = new THREE.LineDashedMaterial({
        color: 0x0f6cbd,
        dashSize: 0.9,
        gapSize: 0.45,
        transparent: true,
        opacity: 0.7,
        depthTest: true,
      });
      const line = new THREE.Line(geom, mat);
      line.computeLineDistances();
      grp.add(line);
    }

    for (const bbl of layout.bubbles) {
      const rimPt = {
        x: bbl.lineEnd.x + bbl.dirOut.x * (0.75 * R),
        y: bbl.lineEnd.y + bbl.dirOut.y * (0.75 * R),
      };
      const endScene = toScenePoint({ x: bbl.lineEnd.x, y: bbl.lineEnd.y, z: zBim }, originOffset);
      const rimScene = toScenePoint({ x: rimPt.x, y: rimPt.y, z: zBim }, originOffset);
      leaderVerts.push(
        new THREE.Vector3(endScene.x, endScene.y, endScene.z),
        new THREE.Vector3(rimScene.x, rimScene.y, rimScene.z)
      );

      const bPos = toScenePoint({ x: bbl.pos.x, y: bbl.pos.y, z: zBim }, originOffset);
      const bubbleMesh = makeFlatBubbleMesh(bbl.tag, new THREE.Vector3(bPos.x, bPos.y, bPos.z));
      if (bubbleMesh) grp.add(bubbleMesh);
    }

    if (leaderVerts.length > 0) {
      const leaderGeom = new THREE.BufferGeometry().setFromPoints(leaderVerts);
      const leaderMat = new THREE.LineBasicMaterial({
        color: 0x0369a1,
        transparent: true,
        opacity: 0.78,
        depthTest: true,
      });
      grp.add(new THREE.LineSegments(leaderGeom, leaderMat));
    }

    const tickLen = Math.min(0.45 * R, 0.42);
    for (const dim of layout.dimensions) {
      const s1 = toScenePoint({ x: dim.p1.x, y: dim.p1.y, z: zBim }, originOffset);
      const s2 = toScenePoint({ x: dim.p2.x, y: dim.p2.y, z: zBim }, originOffset);
      const e1a = toScenePoint({ x: dim.ext1A.x, y: dim.ext1A.y, z: zBim }, originOffset);
      const e1b = toScenePoint({ x: dim.ext1B.x, y: dim.ext1B.y, z: zBim }, originOffset);
      const e2a = toScenePoint({ x: dim.ext2A.x, y: dim.ext2A.y, z: zBim }, originOffset);
      const e2b = toScenePoint({ x: dim.ext2B.x, y: dim.ext2B.y, z: zBim }, originOffset);

      const p1Vec = new THREE.Vector3(s1.x, s1.y + 0.008, s1.z);
      const p2Vec = new THREE.Vector3(s2.x, s2.y + 0.008, s2.z);
      dimVerts.push(
        p1Vec,
        p2Vec,
        new THREE.Vector3(e1a.x, e1a.y + 0.008, e1a.z),
        new THREE.Vector3(e1b.x, e1b.y + 0.008, e1b.z),
        new THREE.Vector3(e2a.x, e2a.y + 0.008, e2a.z),
        new THREE.Vector3(e2b.x, e2b.y + 0.008, e2b.z)
      );

      // 45° diagonal architectural CAD ticks at both dimension endpoints
      const dx = s2.x - s1.x;
      const dz = s2.z - s1.z;
      const segLen = Math.hypot(dx, dz);
      if (segLen > 1e-4) {
        const vx = dx / segLen;
        const vz = dz / segLen;
        const px = -vz;
        const pz = vx;
        const tx = (vx + px) * Math.SQRT1_2 * tickLen;
        const tz = (vz + pz) * Math.SQRT1_2 * tickLen;
        for (const end of [p1Vec, p2Vec]) {
          dimVerts.push(
            new THREE.Vector3(end.x - tx, end.y + 0.002, end.z - tz),
            new THREE.Vector3(end.x + tx, end.y + 0.002, end.z + tz)
          );
        }

        if (dim.distanceMeters >= 0.75 || dim.isTotal) {
          const midVec = new THREE.Vector3((s1.x + s2.x) * 0.5, (s1.y + s2.y) * 0.5, (s1.z + s2.z) * 0.5);
          const pillMesh = makeFlatDimPillMesh(dim.label, midVec, dx, dz, segLen, dim.isTotal);
          if (pillMesh) grp.add(pillMesh);
        }
      }
    }

    if (dimVerts.length > 0) {
      const dimGeom = new THREE.BufferGeometry().setFromPoints(dimVerts);
      const dimMat = new THREE.LineBasicMaterial({
        color: 0x0369a1,
        transparent: true,
        opacity: 0.9,
        depthTest: true,
      });
      grp.add(new THREE.LineSegments(dimGeom, dimMat));
    }

    requestRender();
  }, [
    show3dGrids,
    ifcGridAxes,
    ifcStoreys,
    gridDimMode,
    gridDimUnit,
    gridElevationOverride,
    isTH,
    originOffset,
    sceneAnchorVersion,
    toScenePoint,
    requestRender,
  ]);

  useEffect(() => {
    requestRender();
  }, [pinnedIssues, selectedIssue?.id, pinSettings, showPushpins, requestRender]);

  // Helper: Focus Camera on Selected Issue or Preset
  const flyToPoint = (target: THREE.Vector3, offset: THREE.Vector3) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;
    wheelZoomGoalRef.current = null;
    syncCameraUpUpright(cam, ctrl);
    ctrl.target.copy(target);
    cam.position.copy(target).add(offset);
    ctrl.update();
    requestRender();
  };

  const handleFocusElement = (targetElementKey: string | null, fallbackPoint: THREE.Vector3 | null) => {
    const modelsRoot = modelsRootRef.current;
    if (targetElementKey && modelsRoot) {
      const box = new THREE.Box3();
      modelsRoot.traverse((obj) => {
        if (!(obj instanceof THREE.Mesh) || !obj.visible) return;
        const ud = obj.userData as {
          isBatched?: boolean;
          modelId?: string;
          expressId?: number;
          elementRanges?: BatchedElementRange[];
        };
        if (ud.isBatched && ud.elementRanges) {
          for (const r of ud.elementRanges) {
            if (makeElementKey(ud.modelId, r.expressId) === targetElementKey) {
              box.union(worldElementBounds(obj, r));
            }
          }
          return;
        }
        if (makeElementKey(ud.modelId, ud.expressId) === targetElementKey) {
          box.expandByObject(obj);
        }
      });
      if (!box.isEmpty()) {
        const center = new THREE.Vector3();
        const size = new THREE.Vector3();
        box.getCenter(center);
        box.getSize(size);
        const dist = Math.max(size.x, size.y, size.z, 3.5) * 1.4;
        flyToPoint(center, new THREE.Vector3(dist * 0.8, dist * 0.55, dist * 0.8));
        return;
      }
    }
    if (fallbackPoint) {
      flyToPoint(fallbackPoint, new THREE.Vector3(4.5, 3.2, 4.5));
    }
  };

  const lastFocusSeqRef = useRef<number>(-1);
  useEffect(() => {
    if (!focusElementRequest || focusElementRequest.seq === lastFocusSeqRef.current) return;
    const modelNameById = new Map(federatedModels.map(model => [model.id, model.name]));
    const modelNames = Array.from(modelNameById.values());
    const reference = { ...focusElementRequest, model: focusElementRequest.modelName ?? "" };
    const candidates = elementIndex.filter(entry =>
      issueRefMatchesIfcElement(reference, entry, modelNameById.get(entry.modelId) ?? "", modelNames));
    const match = candidates.length === 1 ? candidates[0] : null;
    if (match) lastFocusSeqRef.current = focusElementRequest.seq;

    const rawPt =
      selectedIssue && selectedIssue.pinMetersX != null && selectedIssue.pinMetersY != null
        ? toScenePoint(
            {
              x: selectedIssue.pinMetersX,
              y: selectedIssue.pinMetersY,
              z: selectedIssue.pinMetersZ ?? 2.8,
            },
            originOffset
          )
        : null;
    const fallbackPt = rawPt ? new THREE.Vector3(rawPt.x, rawPt.y, rawPt.z) : null;

    if (match) {
      setPickedElement(match);
      handleFocusElement(makeElementKey(match.modelId, match.expressId), fallbackPt);
    } else if (fallbackPt) {
      handleFocusElement(null, fallbackPt);
    }
  }, [focusElementRequest, elementIndex, federatedModels, selectedIssue, originOffset]);

  const handleRestoreNavisCamera = () => {
    const camPose = selectedIssue?.cameraPose;
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!camPose || !cam || !ctrl) {
      handleFocusIssue();
      return;
    }
    const pose = bimCameraPoseToThree(camPose, originOffset);
    if (![pose.eye.x, pose.eye.y, pose.eye.z].every(Number.isFinite)) {
      handleFocusIssue();
      return;
    }
    const anchor = sceneAnchorRef.current;
    const toLocal = (point: typeof pose.eye) => ({
      x: point.x - anchor.x, y: point.y - anchor.y, z: point.z - anchor.z,
    });
    const eye = toLocal(pose.eye);
    const target = toLocal(pose.target);
    cameraAnimRef.current = null;
    wheelZoomGoalRef.current = null;
    clearPinnedPivot();
    freeOrbitTiltedRef.current = false;
    const damping = ctrl.enableDamping;
    ctrl.enableDamping = false;
    ctrl.update();
    cam.position.set(eye.x, eye.y, eye.z);
    ctrl.target.set(target.x, target.y, target.z);
    cam.up.set(pose.up.x, pose.up.y, pose.up.z).normalize();

    // OrbitControls caches the up-axis rotation at construction.
    const frame = ctrl as OrbitControls & { _quat: THREE.Quaternion; _quatInverse: THREE.Quaternion };
    frame._quat.setFromUnitVectors(cam.up, new THREE.Vector3(0, 1, 0));
    frame._quatInverse.copy(frame._quat).invert();

    // A narrow perspective projection approximates orthographic framing at the focus plane.
    cam.userData.restoredOrthographic = !pose.isPerspective;
    cam.fov = pose.isPerspective ? pose.fov : 15;
    cam.zoom = pose.isPerspective ? 1 : Math.tan(Math.PI / 24) / Math.tan(pose.fov * Math.PI / 360);
    cam.updateProjectionMatrix();
    ctrl.update();
    ctrl.enableDamping = damping;

    const bounds = bimSectionBoxToThreeBounds(camPose.sectionBox, originOffset);
    resetSectionBoxOffsetsState();
    setSectionBoxAnchor(bounds ? { kind: "bounds", bounds: { min: toLocal(bounds.min), max: toLocal(bounds.max) } } : { kind: "issue" });
    setSectionBoxMode(bounds ? "pose" : "off");
    requestRender();
  };

  const handleFocusIssue = () => {
    if (!selectedIssue || selectedIssue.pinMetersX == null || selectedIssue.pinMetersY == null) return;
    clearPinnedPivot();
    const p3 = toScenePoint(
      {
        x: selectedIssue.pinMetersX,
        y: selectedIssue.pinMetersY,
        z: selectedIssue.pinMetersZ ?? 2.8,
      },
      originOffset
    );
    flyToPoint(new THREE.Vector3(p3.x, p3.y, p3.z), new THREE.Vector3(5.5, 4.0, 5.5));
  };
  handleFocusIssueRef.current = handleFocusIssue;
  handleRestoreNavisCameraRef.current = handleRestoreNavisCamera;

  const handleCameraPreset = (preset: "iso" | "top" | "front") => {
    const ctrl = controlsRef.current;
    const target = ctrl ? ctrl.target.clone() : new THREE.Vector3(11, 2, -8);
    if (preset === "iso") flyToPoint(target, new THREE.Vector3(14, 11, 14));
    if (preset === "top") flyToPoint(target, new THREE.Vector3(0, 26, 0.01));
    if (preset === "front") flyToPoint(target, new THREE.Vector3(0, 2, 22));
  };

  const disposeAndRemoveModelGroup = useCallback((modelsRoot: THREE.Group, targetName: string) => {
    const existing = modelsRoot.getObjectByName(targetName);
    if (!existing) return;
    disposeObjectResources(existing, getSharedSceneMaterials());
    modelsRoot.remove(existing);
    if (modelsRoot.children.length === 0) {
      sceneAnchorRef.current = { x: 0, y: 0, z: 0 };
      setSceneAnchorVersion((v) => v + 1);
    }
  }, [getSharedSceneMaterials]);

  useEffect(() => {
    if (!modelPillMenuId) return;
    const onDocMouseDown = (ev: MouseEvent) => {
      const el = ev.target as HTMLElement | null;
      if (el?.closest?.("[data-model-pill-menu]")) return;
      setModelPillMenuId(null);
    };
    const onKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") setModelPillMenuId(null);
    };
    document.addEventListener("mousedown", onDocMouseDown);
    window.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("mousedown", onDocMouseDown);
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [modelPillMenuId]);

  // Load real .ifc or .bimfrag file into Three.js + IndexedDB
  const mountParsedIfc = async (
    modelId: string,
    modelName: string,
    fileHash: string,
    buffer: ArrayBuffer,
    options?: {
      skipRegister?: boolean;
      skipCacheWrite?: boolean;
      initialVisible?: boolean;
      discipline?: string;
      versionTag?: string;
      replaceModelId?: string;
      sourceKind?: "ifc" | "bimfrag";
    }
  ) => {
    const modelsRoot = modelsRootRef.current;
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!modelsRoot || !cam || !ctrl) return;

    const WebIFC = await import("web-ifc");
    const ifcApi = new WebIFC.IfcAPI();
    ifcApi.SetWasmPath("/wasm/", true);
    await ifcApi.Init(undefined, true);

    const modelHandle = ifcApi.OpenModel(new Uint8Array(buffer), {
      COORDINATE_TO_ORIGIN: false,
    });

    interface RawMeshItem {
      pos: Float32Array;
      norm: Float32Array;
      idxCopy: Uint32Array;
      matArr: number[];
      worldCenter: { x: number; y: number; z: number };
      r: number;
      g: number;
      b: number;
      opacity: number;
      discipline: string;
      expId: number;
      revitTag: string;
      globalId?: string;
      ifcTypeName: string;
      elemName: string;
    }

    const rawMeshes: RawMeshItem[] = [];
    const modelGroup = new THREE.Group();
    modelGroup.name = modelId;
    const extractedIndex: IfcElementIndexEntry[] = [];
    const indexByExpressId = new Map<number, IfcElementIndexEntry>();
    let extractedMeta: { gridAxes: IfcGridAxisLine[]; storeys: IfcStoreyInfo[] } | null = null;

    try {
      ifcApi.StreamAllMeshes(
        modelHandle,
        (flatMesh) => {
          const expId = flatMesh.expressID;
          let entry = indexByExpressId.get(expId);
          let ifcTypeName = entry?.ifcType ?? "IfcProduct";
          let revitTag = entry?.revitElementId ?? "";
          let globalId = entry?.globalId ?? "";
          let elemName = entry?.name ?? "";
          let discipline = entry?.discipline ?? "OTHER";

          if (!entry) {
            try {
              const line = ifcApi.GetLine(modelHandle, expId, false) as Record<string, unknown> | undefined;
              if (line) {
                const typeCode = Number(line.type);
                if (Number.isFinite(typeCode)) {
                  try {
                    const resolvedName = ifcApi.GetNameFromTypeCode(typeCode);
                    if (resolvedName) ifcTypeName = resolvedName;
                  } catch {
                    ifcTypeName = String(typeCode);
                  }
                } else if (line.type != null) {
                  ifcTypeName = String(line.type);
                }
                const tagObj = line.Tag as { value?: unknown } | undefined;
                const gidObj = line.GlobalId as { value?: unknown } | undefined;
                const nameObj = line.Name as { value?: unknown } | undefined;
                if (tagObj?.value != null) revitTag = String(tagObj.value);
                if (gidObj?.value != null) globalId = String(gidObj.value);
                if (nameObj?.value != null) elemName = String(nameObj.value);
              }
            } catch {
              // ignore optional metadata error
            }
            discipline = inferElementDisciplineFromIfcType(ifcTypeName);
            entry = {
              expressId: expId,
              revitElementId: revitTag || undefined,
              globalId: globalId || undefined,
              ifcType: ifcTypeName,
              name: elemName || undefined,
              discipline,
              modelId,
            };
            indexByExpressId.set(expId, entry);
            extractedIndex.push(entry);
          }

          const count = flatMesh.geometries.size();
          for (let i = 0; i < count; i++) {
            const placed = flatMesh.geometries.get(i);
            const geom = ifcApi.GetGeometry(modelHandle, placed.geometryExpressID);
            try {
              const verts = ifcApi.GetVertexArray(geom.GetVertexData(), geom.GetVertexDataSize());
              const indices = ifcApi.GetIndexArray(geom.GetIndexData(), geom.GetIndexDataSize());

              const numVerts = Math.floor(verts.length / 6);
              if (numVerts === 0 || indices.length === 0) continue;

              const pos = new Float32Array(numVerts * 3);
              const norm = new Float32Array(numVerts * 3);
              let minLx = Infinity, minLy = Infinity, minLz = Infinity;
              let maxLx = -Infinity, maxLy = -Infinity, maxLz = -Infinity;
              for (let v = 0; v < numVerts; v++) {
                const vx = verts[v * 6];
                const vy = verts[v * 6 + 1];
                const vz = verts[v * 6 + 2];
                pos[v * 3] = vx;
                pos[v * 3 + 1] = vy;
                pos[v * 3 + 2] = vz;
                if (vx < minLx) minLx = vx;
                if (vx > maxLx) maxLx = vx;
                if (vy < minLy) minLy = vy;
                if (vy > maxLy) maxLy = vy;
                if (vz < minLz) minLz = vz;
                if (vz > maxLz) maxLz = vz;
                norm[v * 3] = verts[v * 6 + 3];
                norm[v * 3 + 1] = verts[v * 6 + 4];
                norm[v * 3 + 2] = verts[v * 6 + 5];
              }

              const idxCopy = new Uint32Array(indices);
              const matArr = Array.from(placed.flatTransformation);
              const lx = (minLx + maxLx) * 0.5;
              const ly = (minLy + maxLy) * 0.5;
              const lz = (minLz + maxLz) * 0.5;
              const worldCenter = {
                x: matArr[0] * lx + matArr[4] * ly + matArr[8] * lz + matArr[12],
                y: matArr[1] * lx + matArr[5] * ly + matArr[9] * lz + matArr[13],
                z: matArr[2] * lx + matArr[6] * ly + matArr[10] * lz + matArr[14],
              };

              const col = placed.color;
              const rawAlpha = col && typeof col.w === "number" && Number.isFinite(col.w) ? col.w : 1;
              const opacity = rawAlpha > 0.05 ? rawAlpha : 1;
              const r = col && Number.isFinite(col.x) ? col.x : 0.78;
              const g = col && Number.isFinite(col.y) ? col.y : 0.82;
              const b = col && Number.isFinite(col.z) ? col.z : 0.86;

              rawMeshes.push({
                pos,
                norm,
                idxCopy,
                matArr,
                worldCenter,
                r,
                g,
                b,
                opacity,
                discipline,
                expId,
                revitTag,
                globalId,
                ifcTypeName,
                elemName,
              });
            } finally {
              if (typeof (geom as { delete?: () => void }).delete === "function") {
                (geom as { delete: () => void }).delete();
              }
            }
          }
          const fmAny = flatMesh as { delete?: () => void; geometries?: { delete?: () => void } };
          if (typeof fmAny.geometries?.delete === "function") fmAny.geometries.delete();
          if (typeof fmAny.delete === "function") fmAny.delete();
        },
        true
      );

      const { gridAxes, storeys } = extractIfcGridsAndStoreys(ifcApi, modelHandle, {
        IFCGRID: WebIFC.IFCGRID,
        IFCBUILDINGSTOREY: WebIFC.IFCBUILDINGSTOREY,
        IFCSIUNIT: WebIFC.IFCSIUNIT,
      });
      extractedMeta = { gridAxes, storeys };
    } finally {
      try {
        ifcApi.CloseModel(modelHandle);
      } catch {
        // ignore if already closed
      }
      try {
        ifcApi.Dispose();
      } catch {
        // ignore dispose error
      }
    }

    if (rawMeshes.length === 0) {
      throw new Error(
        isTH
          ? `ไม่พบเรขาคณิต 3D ในไฟล์ ${modelName} (ตรวจสอบใน Revit ว่า 3D View เปิด Elements ไว้ก่อน Export IFC)`
          : `No 3D mesh geometry found in ${modelName} (check visible 3D elements before exporting IFC).`
      );
    }

    // Compute Float64 median world center across all streamed meshes to rebase Shared Coordinates cleanly
    const xs = rawMeshes.map((m) => m.worldCenter.x).sort((a, b) => a - b);
    const ys = rawMeshes.map((m) => m.worldCenter.y).sort((a, b) => a - b);
    const zs = rawMeshes.map((m) => m.worldCenter.z).sort((a, b) => a - b);
    const mid = Math.floor(rawMeshes.length / 2);
    const medX = xs[mid];
    const medY = ys[mid];
    const medZ = zs[mid];

    const hasOtherSurvivingModel = modelsRoot.children.some(
      (child) =>
        child.name !== modelId &&
        (!options?.replaceModelId || child.name !== options.replaceModelId)
    );
    const ancCur = sceneAnchorRef.current;
    if (!hasOtherSurvivingModel) {
      const nextAnchor =
        Math.hypot(medX, medY, medZ) > 500
          ? { x: medX, y: medY, z: medZ }
          : { x: 0, y: 0, z: 0 };
      if (
        nextAnchor.x !== ancCur.x ||
        nextAnchor.y !== ancCur.y ||
        nextAnchor.z !== ancCur.z
      ) {
        sceneAnchorRef.current = nextAnchor;
        setSceneAnchorVersion((v) => v + 1);
      }
    }

    const anc = sceneAnchorRef.current;
    const batches = batchIfcSubMeshes(rawMeshes as RawIfcSubMesh[], anc);
    for (const b of batches) {
      const bufGeom = new THREE.BufferGeometry();
      bufGeom.setAttribute("position", new THREE.BufferAttribute(b.positions, 3));
      bufGeom.setAttribute("normal", new THREE.BufferAttribute(b.normals, 3));
      bufGeom.setIndex(new THREE.BufferAttribute(b.indices, 1));

      const mat = new THREE.MeshLambertMaterial({
        color: new THREE.Color(b.r, b.g, b.b),
        transparent: b.opacity < 0.99,
        opacity: b.opacity,
        side: b.doubleSided ? THREE.DoubleSide : THREE.FrontSide,
      });

      const mesh = new THREE.Mesh(bufGeom, mat);
      mesh.userData = {
        isBatched: true,
        modelId,
        discipline: b.discipline,
        origMaterial: mat,
        origIndices: b.indices,
        elementRanges: b.elementRanges,
      };
      modelGroup.add(mesh);
    }

    if (extractedMeta && (extractedMeta.gridAxes.length > 0 || extractedMeta.storeys.length > 0)) {
      onIfcMetadataExtracted?.(extractedMeta);
    }

    // Guard against scene unmount while web-ifc WASM was parsing
    if (modelsRootRef.current !== modelsRoot) {
      disposeObjectResources(modelGroup, getSharedSceneMaterials());
      return;
    }

    // Remove any replaced/same-id model group cleanly
    if (options?.replaceModelId && options.replaceModelId !== modelId) {
      disposeAndRemoveModelGroup(modelsRoot, options.replaceModelId);
      restoredModelIdsRef.current.delete(options.replaceModelId);
      failedModelIdsRef.current.delete(options.replaceModelId);
    }
    disposeAndRemoveModelGroup(modelsRoot, modelId);

    if (options?.initialVisible === false) {
      modelGroup.visible = false;
    }
    modelsRoot.add(modelGroup);
    alignModelOrigin(modelGroup, federatedModelsRef.current.find(model => model.id === modelId), originRef.current, anc);
    restoredModelIdsRef.current.add(modelId);
    failedModelIdsRef.current.delete(modelId);
    setModelsMountedVersion((v) => v + 1);

    // Cache IFC payload in IndexedDB keyed by fileHash for instant repeat visits
    if (!options?.skipCacheWrite) {
      await putCachedFrag({
        fileHash,
        modelKey: modelName,
        name: modelName,
        discipline: options?.discipline || "FEDERATED",
        versionTag: options?.versionTag || "V1",
        sizeBytes: buffer.byteLength,
        sourceKind: options?.sourceKind || "ifc",
        ifcBytes: buffer,
        elementIndex: extractedIndex,
        cachedAtUtc: new Date().toISOString(),
      });
      await clearOldFragVersions(modelName, fileHash);
    }

    // Frame loaded model bounding box (outlier-resilient + dynamic camera near/far)
    frameCameraToRoot(modelsRoot, cam, ctrl);
    requestRender();

    setElementIndex((prev) => [
      ...prev.filter(
        (e) =>
          e.modelId !== modelId &&
          (!options?.replaceModelId || e.modelId !== options.replaceModelId)
      ),
      ...extractedIndex,
    ]);
    if (
      pickedElementRef.current &&
      options?.replaceModelId &&
      pickedElementRef.current.modelId === options.replaceModelId
    ) {
      setPickedElement(null);
      selectedMeshCenterRef.current = null;
    }

    if (!options?.skipRegister) {
      onRegisterModel(
        {
          id: modelId,
          name: modelName,
          discipline: options?.discipline || "FEDERATED",
          versionTag: options?.versionTag || `V${federatedModels.length + 1}`,
          fileHash,
          sizeBytes: buffer.byteLength,
          visible: options?.initialVisible ?? true,
          elementCount: extractedIndex.length,
          sourceKind: options?.sourceKind || "ifc",
        },
        extractedIndex,
        options?.replaceModelId
      );
    }
  };

  const mountParsedIfcRef = useRef(mountParsedIfc);
  mountParsedIfcRef.current = mountParsedIfc;

  // Single-flight sequential queue to restore persisted IFC models from IndexedDB or download from Cloudflare R2.
  // Never cancels mid-queue when federatedModels changes reference during background sync / metadata extraction.
  const drainModelLoadQueue = useCallback(async () => {
    if (modelLoadQueueRunningRef.current) return;
    const modelsRoot = modelsRootRef.current;
    if (!modelsRoot) return;

    modelLoadQueueRunningRef.current = true;
    const sessionId = sceneSessionIdRef.current;
    const deferredNoUrlThisPass = new Set<string>();

    try {
      while (
        sceneSessionIdRef.current === sessionId &&
        modelsRootRef.current === modelsRoot
      ) {
        const curModels = federatedModelsRef.current;
        const activeIds = new Set(curModels.map((m) => m.id));
        for (const child of [...modelsRoot.children]) {
          if (child.name && !activeIds.has(child.name)) {
            disposeAndRemoveModelGroup(modelsRoot, child.name);
            restoredModelIdsRef.current.delete(child.name);
            failedModelIdsRef.current.delete(child.name);
            setFailedModelIds(Array.from(failedModelIdsRef.current));
            setModelsMountedVersion((v) => v + 1);
            requestRender();
          }
        }

        const nextMdl = curModels.find(
          (m) =>
            m.sourceKind !== "demo" &&
            Boolean(m.fileHash) &&
            !modelsRoot.getObjectByName(m.id) &&
            !restoredModelIdsRef.current.has(m.id) &&
            !failedModelIdsRef.current.has(m.id) &&
            !deferredNoUrlThisPass.has(m.id)
        );
        if (!nextMdl) break;

        setLoadingModelId(nextMdl.id);
        const curTH = isTHRef.current;

        try {
          const cached = await getCachedFrag(nextMdl.fileHash);
          if (
            sceneSessionIdRef.current !== sessionId ||
            modelsRootRef.current !== modelsRoot
          ) {
            break;
          }

          const freshMdl =
            federatedModelsRef.current.find((m) => m.id === nextMdl.id) ?? null;
          if (!freshMdl || modelsRoot.getObjectByName(freshMdl.id)) {
            continue;
          }

          if (cached?.ifcBytes) {
            setLoadingMsg(
              curTH
                ? `กำลังโหลด ${freshMdl.name} จากแคช 3D...`
                : `Loading ${freshMdl.name} from 3D cache...`
            );
            await mountParsedIfcRef.current(
              freshMdl.id,
              freshMdl.name,
              freshMdl.fileHash,
              cached.ifcBytes,
              {
                skipRegister: true,
                skipCacheWrite: true,
                initialVisible: freshMdl.visible,
              }
            );
          } else if (freshMdl.downloadUrl) {
            setLoadingMsg(
              curTH
                ? `กำลังดาวน์โหลด ${freshMdl.name} จาก Cloud R2...`
                : `Downloading ${freshMdl.name} from Cloud R2...`
            );
            const resp = await fetch(freshMdl.downloadUrl);
            if (!resp.ok) {
              failedModelIdsRef.current.add(freshMdl.id);
              setFailedModelIds(Array.from(failedModelIdsRef.current));
              if (sceneSessionIdRef.current === sessionId) {
                setIfcError(
                  curTH
                    ? `ดาวน์โหลดโมเดล ${freshMdl.name} จาก Cloud R2 ไม่สำเร็จ (HTTP ${resp.status})`
                    : `Failed to download ${freshMdl.name} from Cloud R2 (HTTP ${resp.status})`
                );
              }
              continue;
            }
            if (
              sceneSessionIdRef.current !== sessionId ||
              modelsRootRef.current !== modelsRoot
            ) {
              break;
            }

            let remoteBuf = await resp.arrayBuffer();
            if (
              freshMdl.sourceKind === "bimfrag" ||
              freshMdl.name.toLowerCase().endsWith(".bimfrag") ||
              freshMdl.name.toLowerCase().endsWith(".zip")
            ) {
              const zip = await JSZip.loadAsync(remoteBuf);
              const ifcEntry = Object.values(zip.files).find((f) =>
                f.name.toLowerCase().endsWith(".ifc")
              );
              if (ifcEntry) {
                remoteBuf = await ifcEntry.async("arraybuffer");
              }
            }
            if (
              sceneSessionIdRef.current !== sessionId ||
              modelsRootRef.current !== modelsRoot
            ) {
              break;
            }
            const latestMdl =
              federatedModelsRef.current.find((m) => m.id === freshMdl.id) ?? freshMdl;
            await mountParsedIfcRef.current(
              latestMdl.id,
              latestMdl.name,
              latestMdl.fileHash,
              remoteBuf,
              {
                skipRegister: true,
                skipCacheWrite: false,
                initialVisible: latestMdl.visible,
              }
            );
          } else {
            // URL may not have arrived yet from /api/cloud-models; defer for this pass only (never mark restored)
            deferredNoUrlThisPass.add(freshMdl.id);
          }
        } catch (err) {
          failedModelIdsRef.current.add(nextMdl.id);
          setFailedModelIds(Array.from(failedModelIdsRef.current));
          if (sceneSessionIdRef.current === sessionId) {
            const errTH = isTHRef.current;
            setIfcError(
              errTH
                ? `โหลดโมเดล ${nextMdl.name} ไม่สำเร็จ (${
                    err instanceof Error ? err.message : "ตรวจสอบการเชื่อมต่อหรือ CORS ของ R2"
                  })`
                : `Failed to load ${nextMdl.name}: ${
                    err instanceof Error ? err.message : "check network or R2 CORS"
                  }`
            );
          }
        }
      }
    } finally {
      modelLoadQueueRunningRef.current = false;
      if (sceneSessionIdRef.current === sessionId) {
        setLoadingModelId(null);
        setLoadingMsg("");
        const hasMorePending =
          modelsRootRef.current === modelsRoot &&
          federatedModelsRef.current.some(
            (m) =>
              m.sourceKind !== "demo" &&
              Boolean(m.fileHash) &&
              !modelsRoot.getObjectByName(m.id) &&
              !restoredModelIdsRef.current.has(m.id) &&
              !failedModelIdsRef.current.has(m.id) &&
              !deferredNoUrlThisPass.has(m.id)
          );
        if (hasMorePending) {
          void drainModelLoadQueue();
        }
      }
    }
  }, [requestRender]);

  const retryFailedModels = useCallback(
    (targetModelId?: string) => {
      if (targetModelId) {
        failedModelIdsRef.current.delete(targetModelId);
        restoredModelIdsRef.current.delete(targetModelId);
      } else {
        for (const id of failedModelIdsRef.current) {
          restoredModelIdsRef.current.delete(id);
        }
        failedModelIdsRef.current.clear();
      }
      setFailedModelIds(Array.from(failedModelIdsRef.current));
      setIfcError("");
      setRetryNonce((n) => n + 1);
    },
    []
  );

  useEffect(() => {
    if (!sceneReady || !modelsRootRef.current) return;
    void drainModelLoadQueue();
  }, [sceneReady, federatedModels, retryNonce, drainModelLoadQueue]);

  const handleModalModelSubmit = async (payload: {
    file: File;
    mode: "add" | "replace";
    targetModelId?: string;
    discipline: string;
    versionTag: string;
    onStep: (step: 1 | 2 | 3) => void;
    onUploadProgress?: (p: CloudUploadProgress) => void;
  }) => {
    const { file, mode, targetModelId, discipline, versionTag, onStep, onUploadProgress } = payload;
    const replaceTarget =
      mode === "replace" && targetModelId
        ? federatedModels.find((m) => m.id === targetModelId)
        : undefined;

    setIfcError("");
    onStep(1);
    setLoadingMsg(isTH ? `กำลังโหลด ${file.name}...` : `Loading ${file.name}...`);
    try {
      const buf = await file.arrayBuffer();
      const fileHash = await computeSha256Hex(buf);
      const cached = await getCachedFrag(fileHash);
      const modelId = `mdl-${fileHash.slice(0, 10)}`;
      const isBimfrag =
        file.name.toLowerCase().endsWith(".bimfrag") || file.name.toLowerCase().endsWith(".zip");
      const sourceKind: "ifc" | "bimfrag" = isBimfrag ? "bimfrag" : "ifc";

      if (isBimfrag) {
        const zip = await JSZip.loadAsync(buf);
        const ifcEntry = Object.values(zip.files).find((f) => f.name.toLowerCase().endsWith(".ifc"));
        if (ifcEntry) {
          const innerBuf = await ifcEntry.async("arraybuffer");
          await mountParsedIfc(modelId, file.name, fileHash, innerBuf, {
            discipline,
            versionTag,
            replaceModelId: replaceTarget?.id,
            initialVisible: replaceTarget?.visible ?? true,
            sourceKind,
          });
        } else {
          throw new Error(".bimfrag archive missing embedded model geometry.");
        }
      } else {
        const useBuf = cached?.ifcBytes ?? buf;
        await mountParsedIfc(modelId, file.name, fileHash, useBuf, {
          discipline,
          versionTag,
          replaceModelId: replaceTarget?.id,
          initialVisible: replaceTarget?.visible ?? true,
          sourceKind,
        });
      }

      onStep(2);
      if (onPublishModelToCloud) {
        setLoadingMsg(
          isTH
            ? `กำลังเตรียมอัปโหลด ${file.name} ขึ้น Cloudflare R2...`
            : `Preparing ${file.name} upload to Cloudflare R2...`
        );
        await onPublishModelToCloud(
          file,
          {
            modelId,
            fileName: file.name,
            discipline,
            versionTag,
            sourceKind,
            fileHash,
            replaceModelId: replaceTarget?.cloudId || replaceTarget?.id,
            replaceFileName: replaceTarget?.name,
          },
          {
            onProgress: (p) => {
              onUploadProgress?.(p);
              if (p.stage === "uploading") {
                setLoadingMsg(
                  isTH
                    ? `กำลังอัปโหลด ${file.name} ขึ้น Cloudflare R2 — ${p.percent}% (${formatUploadProgressLabel(
                        p.loadedBytes,
                        p.totalBytes
                      )})`
                    : `Uploading ${file.name} to Cloudflare R2 — ${p.percent}% (${formatUploadProgressLabel(
                        p.loadedBytes,
                        p.totalBytes
                      )})`
                );
              } else if (p.stage === "saving") {
                setLoadingMsg(
                  isTH
                    ? `กำลังบันทึกข้อมูล ${file.name} ลง Supabase...`
                    : `Saving ${file.name} metadata to Supabase...`
                );
              }
            },
          }
        );
      }

      onStep(3);
      setLoadingMsg("");
    } catch (err) {
      console.error("[TrackAViewport] IFC load failed:", err);
      const msg = err instanceof Error ? err.message : "Failed to load .ifc/.bimfrag";
      setIfcError(msg);
      setLoadingMsg("");
      throw err instanceof Error ? err : new Error(msg);
    }
  };

  const handleDeleteModelEntry = async (mdl: FederatedModelEntry) => {
    setModelPillMenuId(null);
    const confirmed =
      typeof window === "undefined" ||
      window.confirm(
        isTH
          ? `ต้องการลบโมเดล "${mdl.name}" ออกจากอาคารนี้หรือไม่?\n(การลบจะถอดไฟล์นี้ออกจากรายการ Cloud ของทีมด้วย)`
          : `Remove model "${mdl.name}" from this building?\n(This also deactivates it for the team in Cloud.)`
      );
    if (!confirmed) return;

    if (onRemoveModel) {
      const removed = await onRemoveModel(mdl);
      if (removed === false) return;
    }

    if (modelsRootRef.current) {
      disposeAndRemoveModelGroup(modelsRootRef.current, mdl.id);
      restoredModelIdsRef.current.delete(mdl.id);
      failedModelIdsRef.current.delete(mdl.id);
      setFailedModelIds(Array.from(failedModelIdsRef.current));
      requestRender();
    }
    setElementIndex((prev) => prev.filter((e) => e.modelId !== mdl.id));
    if (pickedElement?.modelId === mdl.id) {
      setPickedElement(null);
      selectedMeshCenterRef.current = null;
    }
  };

  const handleExportBimfrag = async () => {
    const zip = new JSZip();
    zip.file(
      "element-index.json",
      JSON.stringify(
        {
          exportedAtUtc: new Date().toISOString(),
          models: federatedModels,
          elements: elementIndex,
        },
        null,
        2
      )
    );
    const out = await zip.generateAsync({ type: "blob" });
    const url = URL.createObjectURL(out);
    const a = document.createElement("a");
    a.href = url;
    a.download = "model-element-index.bimfrag.zip";
    a.click();
    URL.revokeObjectURL(url);
  };

  const getLoadedBatchesForClash = () => {
    const batches:ClashBatch[]=[];
    modelsRootRef.current?.traverse(obj=>{
      if(!(obj instanceof THREE.Mesh) || !obj.userData.isBatched) return;
      const u=obj.userData;
      const model=federatedModels.find(m=>m.id===u.modelId);
      if(model?.visible===false)return;
      const rawPositions = obj.geometry.getAttribute("position").array as Float32Array;
      const aligned = obj.parent && (obj.parent.rotation.y !== 0 || obj.parent.position.lengthSq() !== 0);
      const positions = aligned ? new Float32Array(rawPositions.length) : rawPositions;
      if (aligned) {
        const point = new THREE.Vector3();
        for (let i = 0; i < positions.length; i += 3)
          point.fromArray(rawPositions, i).applyMatrix4(obj.matrixWorld).toArray(positions, i);
      }
      const elementRanges = aligned ? (u.elementRanges as BatchedElementRange[]).map(range => {
        const bounds = worldElementBounds(obj, range);
        return { ...range, boundsMin: bounds.min, boundsMax: bounds.max, center: bounds.getCenter(new THREE.Vector3()) };
      }) : u.elementRanges;
      batches.push({modelId:u.modelId, modelName:model?.name || u.modelId,discipline:resolvePreferredModelDiscipline(model?.discipline, u.discipline),
        elementRanges,indices:u.origIndices,positions});
    });
    return {batches,origin:originOffset,anchor:{...sceneAnchorRef.current},storeys:ifcStoreys,grids:ifcGridAxes};
  };
  const focusClashPoint = (p:Point)=>{
    const cam=cameraRef.current,ctrl=controlsRef.current,renderer=rendererRef.current,container=mountRef.current;
    if(!cam || !ctrl)return;
    clearPinnedPivot();
    syncCameraUpUpright(cam,ctrl);
    if(renderer && container && container.clientWidth>0 && container.clientHeight>0){
      const size = renderer.getSize(new THREE.Vector2());
      if (size.x !== container.clientWidth || size.y !== container.clientHeight) {
        cam.aspect=container.clientWidth/container.clientHeight;
        cam.updateProjectionMatrix();
        renderer.setSize(container.clientWidth,container.clientHeight);
      }
    }
    const target=toScenePoint(p,originOffset);
    cameraAnimRef.current=null;
    ctrl.target.set(target.x,target.y,target.z);
    const pose=clashViewpoint(p);
    const eye=toScenePoint({x:pose.posX,y:pose.posY,z:pose.posZ},originOffset);
    const delta=new THREE.Vector3(eye.x-target.x,eye.y-target.y,eye.z-target.z);
    if(delta.lengthSq()>0.01) delta.setLength(3.6);
    cam.position.set(target.x+delta.x,target.y+delta.y,target.z+delta.z);
    ctrl.update();requestRender();
  };
  const focusClashPointRef = useRef(focusClashPoint);
  focusClashPointRef.current = focusClashPoint;
  useEffect(() => {
    const pt = activeClashHighlight?.row.pointMeters;
    if (!isActive || !pt) return;
    focusClashPointRef.current(pt);
    const raf = requestAnimationFrame(() => focusClashPointRef.current(pt));
    return () => cancelAnimationFrame(raf);
  }, [
    isActive,
    activeClashHighlight?.row.id,
    activeClashHighlight?.row.pointMeters?.x,
    activeClashHighlight?.row.pointMeters?.y,
    activeClashHighlight?.row.pointMeters?.z,
    originOffset,
    sceneAnchorVersion,
  ]);
  const captureCurrentViewportDataUrl=()=>{
    const cam=cameraRef.current,renderer=rendererRef.current,scene=sceneRef.current;
    if(!cam || !renderer || !scene || !renderer.domElement.clientWidth || renderer.getContext().isContextLost())throw new Error("3D viewport unavailable");
    renderer.render(scene,cam);
    const canvas=renderer.domElement;
    const ratio=Math.min(1,1280/Math.max(canvas.width,canvas.height));
    let surface=canvas;
    if(ratio<1) {
      surface=document.createElement("canvas");surface.width=Math.max(1,Math.round(canvas.width*ratio));surface.height=Math.max(1,Math.round(canvas.height*ratio));
      const context=surface.getContext("2d");
      if(!context)throw new Error("Snapshot canvas unavailable");
      context.drawImage(canvas,0,0,surface.width,surface.height);
    }
    const image=surface.toDataURL("image/jpeg",.82);
    if(!image.startsWith("data:image/jpeg;base64,") || image.length<64)throw new Error("Before snapshot unavailable");
    const pos=fromScenePoint(cam.position,originOffset);
    const direction=(v:THREE.Vector3)=>{const end=fromScenePoint(cam.position.clone().add(v),originOffset);return {x:end.x-pos.x,y:end.y-pos.y,z:end.z-pos.z};};
    const dir=direction(cam.getWorldDirection(new THREE.Vector3())),up=direction(new THREE.Vector3(0,1,0).applyQuaternion(cam.quaternion));
    const box=activeSectionBoxRef.current;
    const bounds=new THREE.Box3();
    if(box)for(const x of [box.min.x,box.max.x])for(const y of [box.min.y,box.max.y])for(const z of [box.min.z,box.max.z]){
      const v=fromScenePoint({x,y,z},originOffset);bounds.expandByPoint(new THREE.Vector3(v.x,v.y,v.z));
    }
    return {image,cameraPose:{isPerspective:!cam.userData.restoredOrthographic,fov:cam.getEffectiveFOV(),posX:pos.x,posY:pos.y,posZ:pos.z,dirX:dir.x,dirY:dir.y,dirZ:dir.z,
      upX:up.x,upY:up.y,upZ:up.z,sectionBox:box?{minX:bounds.min.x,minY:bounds.min.y,minZ:bounds.min.z,maxX:bounds.max.x,maxY:bounds.max.y,maxZ:bounds.max.z}:undefined}};
  };
  React.useImperativeHandle(clashApiRef,()=>({getLoadedBatchesForClash,focusClashPoint,captureCurrentViewportDataUrl}));
  useEffect(() => {
    const mesh = previewPinMeshRef.current;
    if (!mesh) return;
    if (draftPinPoint) {
      const p3 = toScenePoint(draftPinPoint, originOffset);
      mesh.position.set(p3.x, p3.y, p3.z);
      mesh.visible = true;
    } else if (!placing) {
      mesh.visible = false;
    }
    requestRender();
  }, [draftPinPoint, originOffset, placing, requestRender, toScenePoint]);
  // Navigation Bar mode → left mouse button: Select (pick), Constrained/Free Orbit or Pan
  // (all 1:1 cursor/pivot driven in pointer capture listeners; OrbitControls retains touch pinch).
  useEffect(() => {
    navInteractionRef.current = { navMode, placing, measureOn: anyMeasureActive };
    const ctrl = controlsRef.current;
    if (ctrl) {
      ctrl.mouseButtons = {
        ...ctrl.mouseButtons,
        LEFT: null,
        MIDDLE: null,
        RIGHT: null,
      };
    }
  }, [navMode, placing, anyMeasureActive]);

  const handleCanvasClick = (e: React.MouseEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;

    if (leftDownPosRef.current) {
      const moved = Math.hypot(
        e.clientX - leftDownPosRef.current.x,
        e.clientY - leftDownPosRef.current.y
      );
      if (moved > 5) return;
    }
    // Orbit / Pan modes use the left button for navigation only (no accidental re-selection).
    if (navMode !== "select" && !placing && !anyMeasureActive) return;

    const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
    if (!hit) {
      if (!anyMeasureActive) {
        setPickedElement(null);
        selectedMeshCenterRef.current = null;
      }
      return;
    }

    if (placing && onPinDraft) {
      if (!hit.object.userData.isBatched && hit.object.userData.expressId==null)return;
      const picked=selectHitObject(hit).element;
      if(!picked)return;
      try {
        const point=fromScenePoint(hit.point,originOffset);
        const {level,gridLocation}=spatialLocation(point,ifcStoreys,ifcGridAxes);
        const revitId = Number(picked.revitElementId);
        const hasRevitId = Number.isSafeInteger(revitId) && revitId > 0;
        const elementId = hasRevitId ? revitId : picked.expressId;
        const model=federatedModels.find(m=>m.id===picked.modelId)?.name ?? picked.modelId;
        if (previewPinMeshRef.current) {
          previewPinMeshRef.current.visible = false;
        }
        onPinDraft(newSpatialIssue(point,captureCurrentViewportDataUrl(),{title:picked.name || "3D Pin",level,location:gridLocation,sourceType:"Manual",
          sourceReference:"manual:pin:"+makeElementKey(picked.modelId,picked.expressId),elementRefs:[{role:"Primary",model,elementId,idKind:hasRevitId?"revit":"ifcExpress",ifcGlobalId:picked.globalId}]}));
        setPinPlacementActive(false);
        hideHoverPinOverlay();
      }catch(err){setPinError(String(err));}
      return;
    }
    if (spotToolActive) {
      const bimPt = fromScenePoint(hit.point, originOffset);
      const ud = hit.object.userData as {
        isBatched?: boolean;
        elementRanges?: BatchedElementRange[];
        pickRanges?: BatchedElementRange[];
        ifcType?: string;
        name?: string;
      };
      let elementLabel: string | undefined;
      if (ud.isBatched && ud.elementRanges && hit.faceIndex != null) {
        const match = findElementRangeByFaceIndex(ud.pickRanges ?? ud.elementRanges, hit.faceIndex);
        elementLabel = match?.name || match?.ifcType || undefined;
      } else {
        elementLabel = ud.name || ud.ifcType || undefined;
      }
      const storeyRelativeLabel = formatRelativeStoreyElevation(bimPt.z, ifcStoreys, spotUnit);
      const { gridLocation } = spatialLocation(bimPt, ifcStoreys, ifcGridAxes);
      setSpotAnnotations((prev) => [
        ...prev,
        {
          id: `spot-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
          kind: measureTool === "coordinate" ? "coordinate" : "elevation",
          bimMeters: bimPt,
          elementLabel,
          storeyRelativeLabel,
          gridLabel: gridLocation || undefined,
        },
      ]);
      return;
    }

    if (measureOn && measureGroupRef.current) {
      const pt = hit.point.clone();
      const nextPts = measurePts.length >= 2 ? [pt] : [...measurePts, pt];
      setMeasurePts(nextPts);
      clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());

      for (const p of nextPts) {
        const dot = new THREE.Mesh(
          new THREE.SphereGeometry(0.12, 12, 12),
          new THREE.MeshBasicMaterial({ color: 0xb45309 })
        );
        dot.position.copy(p);
        measureGroupRef.current.add(dot);
      }
      if (nextPts.length === 2) {
        const lineGeom = new THREE.BufferGeometry().setFromPoints(nextPts);
        measureGroupRef.current.add(
          new THREE.Line(lineGeom, new THREE.LineBasicMaterial({ color: 0xb45309 }))
        );
        setMeasureDistM(Number(nextPts[0].distanceTo(nextPts[1]).toFixed(3)));
      } else {
        setMeasureDistM(null);
      }
      requestRender();
      return;
    }

    selectHitObject(hit);
    requestRender();
  };

  const handleCaptureSnapshot = () => {
    const renderer = rendererRef.current;
    const scene = sceneRef.current;
    const cam = cameraRef.current;
    if (!renderer || !scene || !cam) return;
    renderer.render(scene, cam);
    let dataUrl = renderer.domElement.toDataURL("image/png");
    const spots = spotAnnotationsRef.current;
    if (spots.length > 0) {
      const width = renderer.domElement.clientWidth;
      const height = renderer.domElement.clientHeight;
      if (width > 0 && height > 0) {
        const projVec = new THREE.Vector3();
        const items: Array<{
          x: number;
          y: number;
          kind: "elevation" | "coordinate";
          mainText: string;
          subText?: string;
        }> = [];
        for (const ann of spots) {
          const p3 = toScenePoint(ann.bimMeters, originRef.current);
          projVec.set(p3.x, p3.y, p3.z).project(cam);
          if (projVec.z < -1 || projVec.z > 1) continue;
          const relStorey =
            formatRelativeStoreyElevation(ann.bimMeters.z, ifcStoreys, spotUnitRef.current) ??
            ann.storeyRelativeLabel;
          const subText = [ann.elementLabel, relStorey, ann.gridLabel]
            .filter((part): part is string => Boolean(part && part.trim()))
            .join(" · ");
          items.push({
            x: (projVec.x * 0.5 + 0.5) * width,
            y: (-projVec.y * 0.5 + 0.5) * height,
            kind: ann.kind,
            mainText: formatSpotMainText(
              ann.kind,
              ann.bimMeters,
              spotUnitRef.current,
              spotNotationRef.current
            ),
            subText: subText || undefined,
          });
        }
        if (items.length > 0) {
          dataUrl = compositeSpotAnnotationsOnImage(renderer.domElement, items);
        }
      }
    }
    onCaptureAfter(dataUrl);
  };
  handleCaptureSnapshotRef.current = handleCaptureSnapshot;

  useEffect(() => {
    if (!viewportCommand || viewportCommand.seq === lastViewportCmdSeqRef.current) return;
    if (!selectedIssue || selectedIssue.id !== viewportCommand.issueId) return;
    lastViewportCmdSeqRef.current = viewportCommand.seq;

    if (viewportCommand.action === "focus") {
      handleFocusIssueRef.current();
    } else if (viewportCommand.action === "navisCam") {
      handleRestoreNavisCameraRef.current();
    } else if (viewportCommand.action === "isolateDim") {
      setIsolateMode("dim");
    } else if (viewportCommand.action === "section3m") {
      resetSectionBoxOffsetsState();
      setSectionBoxAnchor({ kind: "issue" });
      setSectionBoxMode("3m");
    } else if (viewportCommand.action === "captureAfter") {
      requestAnimationFrame(() => handleCaptureSnapshotRef.current());
    }
  }, [viewportCommand, selectedIssue]);

  const matchedIndexEntry = useMemo(() => {
    if (!selectedIssue) return pickedElement;
    const names = new Map(federatedModels.map(model => [model.id, model.name]));
    const loadedNames = Array.from(names.values());
    return (
      elementIndex.find(entry => selectedIssue.elementRefs.some(ref =>
        issueRefMatchesIfcElement(ref, entry, names.get(entry.modelId) ?? "", loadedNames)
      )) ?? pickedElement
    );
  }, [selectedIssue, elementIndex, pickedElement, federatedModels]);
  const hasMobileIssueBar = Boolean(selectedIssue && !clashOpen);
  const legendBottom = hasMobileIssueBar ? "bottom-16 lg:bottom-3" : "bottom-3";
  const showPinTool = Boolean(onPinDraft && !isReadOnly);
  const showClashTool = Boolean(onClashToggle && !isReadOnly);

  return (
    <section className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full lg:min-h-[420px] lg:flex-none">
      {/* Toolbar */}
      <div className="flex shrink-0 flex-nowrap items-center gap-1.5 overflow-x-auto border-b border-bim-line bg-bim-surfaceAlt px-2 py-1.5 max-lg:whitespace-nowrap max-lg:[scrollbar-width:none] max-lg:[&::-webkit-scrollbar]:hidden max-lg:[&_button:focus-visible]:ring-inset lg:flex-wrap lg:justify-between lg:gap-2 lg:overflow-visible lg:px-3 lg:py-2">
        <div className={`flex items-center gap-1.5 max-lg:shrink-0 lg:flex-wrap ${showPinTool || showClashTool ? "" : "max-lg:hidden"}`}>
          <span className="hidden items-center gap-1.5 text-xs font-bold text-bim-ink lg:inline-flex">
            <Box className="h-4 w-4 text-bim-brand" strokeWidth={2} />
            <span>{isTH ? "โมเดล 3D" : "3D View"}</span>
          </span>
          {(showPinTool || showClashTool) && (
            <div className="inline-flex h-8 items-center gap-0.5 rounded-md border border-bim-lineStrong bg-bim-surface p-0.5">
              {showPinTool && (
                <RichTooltip
                  layout="contents"
                  title={isTH ? "+ ปักหมุดประเด็น" : "+ Pin Issue"}
                  description={isTH ? "เลือกผิวชิ้นงานเพื่อบันทึกภาพก่อนแก้ไข" : "Pick a model surface for the Before snapshot."}
                  hint={isTH
                    ? "คลิกผิวโมเดลเพื่อวางหมุด หรือกด Esc / คลิกขวาเพื่อยกเลิก"
                    : "Click a surface in 3D, or press Esc / right-click to cancel."}
                >
                  <button
                    type="button"
                    aria-pressed={placing}
                    aria-label={isTH ? "ปักหมุดประเด็น" : "Pin Issue"}
                    onClick={() => {
                      setPinError("");
                      hideHoverPinOverlay();
                      setPinPlacementActive(!placing);
                    }}
                    className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded px-2 text-xs whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                      placing
                        ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                        : "font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                    }`}
                  >
                    <MapPin size={14} strokeWidth={1.9} className="shrink-0" aria-hidden />
                    <span>{isTH ? "ปักหมุด" : "Pin"}</span>
                  </button>
                </RichTooltip>
              )}
              {showPinTool && showClashTool && (
                <span className="h-4 w-px shrink-0 bg-bim-line" aria-hidden />
              )}
              {showClashTool && (
                <RichTooltip
                  layout="contents"
                  title={isTH ? "ตรวจ Clash" : "Clash Detection"}
                  description={isTH ? "ตรวจชุดทดสอบและรายงานการชน" : "Inspect test definitions and clash reports."}
                  hint={isTH
                    ? "เทียบชั้นโมเดล นำเข้า XML หรือไฮไลต์ตำแหน่งชนกันใน 3D"
                    : "Compare model layers, import XML reports, or highlight clashes in 3D."}
                >
                  <button
                    type="button"
                    aria-pressed={clashOpen}
                    aria-label={isTH ? "ตรวจ Clash" : "Clash Detection"}
                    onClick={onClashToggle}
                    className={`inline-flex h-7 cursor-pointer items-center gap-1 rounded px-2 text-xs whitespace-nowrap transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                      clashOpen
                        ? "bg-bim-brandSoft font-bold text-bim-brandDark"
                        : "font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                    }`}
                  >
                    <Layers size={14} strokeWidth={1.9} className="shrink-0" aria-hidden />
                    <span>Clash</span>
                  </button>
                </RichTooltip>
              )}
            </div>
          )}
        </div>

        <div className="flex items-center gap-1.5 max-lg:shrink-0 max-lg:[&>*]:shrink-0 lg:flex-wrap">
          {allowManageModels && (
            <>
              <RichTooltip
                className="max-lg:order-last"
                title={isTH ? "เพิ่ม / แทนที่โมเดล 3D (.ifc / .bimfrag)" : "Upload or Replace 3D Model (.ifc / .bimfrag)"}
                description={
                  isTH
                    ? "เปิดหน้าต่างจัดการเพื่อเพิ่มโมเดลใหม่หรือแทนที่ไฟล์เดิมพร้อมซิงก์ Cloud R2"
                    : "Open the model upload dialog to add a new layer or replace an existing revision."
                }
                hint={
                  isTH
                    ? "คลิกเมนูตัวเลือก บนแถบชื่อโมเดลด้านล่างเพื่อแทนที่ไฟล์นั้นโดยตรง"
                    : "Use the options menu on any model pill below to replace it directly"
                }
              >
                <Button
                  variant="secondary"
                  size="sm"
                  onClick={() =>
                    setModelModalState({
                      open: true,
                      mode: hasRealIfcModels ? "replace" : "add",
                      targetId: federatedModels.find((m) => m.sourceKind !== "demo")?.id ?? null,
                    })
                  }
                >
                  <Upload className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                  <span>+ IFC</span>
                </Button>
              </RichTooltip>
              <span className="mx-0.5 hidden h-4 w-px bg-bim-line lg:block" aria-hidden="true" />
            </>
          )}

          <div
            role="group"
            aria-label={isTH ? "โหมดนำทาง 3D" : "3D navigation mode"}
            className="inline-flex items-center gap-0.5 rounded-md border border-bim-lineStrong bg-bim-surface p-0.5"
          >
            {([
              {
                mode: "select" as const,
                icon: MousePointer2,
                title: isTH ? "โหมดเลือก (Select)" : "Select mode",
                description: isTH
                  ? "คลิกซ้ายเลือกชิ้นงาน · ลากกลาง/ขวา = แพน 1:1 · Shift + กลาง/ขวา = หมุนรอบจุด · Ctrl + กลาง = ปัก Pivot"
                  : "Left-click selects elements · Mid/Right drag pans 1:1 · Shift+Mid/Right orbits · Ctrl+Mid pins pivot.",
                hint: isTH ? "ดับเบิลคลิกปุ่มกลาง = ซูมเต็มโมเดล" : "Double-click middle button to zoom extents.",
              },
              {
                mode: "orbit" as const,
                icon: Rotate3d,
                title: isTH ? "หมุนล็อกแกนตั้ง (Orbit)" : "Constrained Orbit",
                description: isTH
                  ? "ลากคลิกซ้ายเพื่อหมุนรอบจุดปัก/ชิ้นที่เลือก/จุดใต้เมาส์ (ตึกไม่เอียง เหมือน Navisworks)"
                  : "Left-drag orbits around pinned pivot, selected item, or cursor surface (no roll, Navisworks-style).",
                hint: isTH ? "Ctrl+คลิกซ้ายหรือกลาง เพื่อปักจุด Pivot ค้างไว้ได้" : "Ctrl+Click/Middle pins a persistent pivot point.",
              },
              {
                mode: "freeOrbit" as const,
                icon: Globe,
                title: isTH ? "หมุนอิสระ 360° (Free Orbit)" : "Free Orbit (360°)",
                description: isTH
                  ? "ลากคลิกซ้ายเพื่อหมุนอิสระทุกแกน 360° ส่องใต้ฝ้า/ปล่องงานระบบโดยไม่ติดล็อกขั้ว"
                  : "Left-drag rotates freely across all axes (360° without pole lock) to inspect undersides and shafts.",
                hint: isTH ? "กดกลับมาโหมด Orbit หรือ ViewCube เพื่อตั้งระดับพื้นให้ตรง" : "Switch back to Orbit or click ViewCube to level upright.",
              },
              {
                mode: "pan" as const,
                icon: Hand,
                title: isTH ? "โหมดเลื่อน (Pan 1:1)" : "Pan mode (1:1)",
                description: isTH ? "ลากคลิกซ้ายเพื่อเลื่อนมุมมองติดเคอร์เซอร์ 1:1 ตามความลึกจริง" : "Left-drag pans 1:1 with the surface depth under the cursor.",
                hint: isTH ? "ล้อเมาส์ซูมตามความลึกใต้เคอร์เซอร์" : "Mouse wheel zooms along the cursor depth.",
              },
            ]).map(({ mode, icon: Icon, title, description, hint }) => (
              <RichTooltip key={mode} title={title} description={description} hint={hint}>
                <button
                  type="button"
                  aria-label={title}
                  aria-pressed={navMode === mode}
                  onClick={() => {
                    if (mode !== "freeOrbit" && freeOrbitTiltedRef.current) {
                      syncCameraUpUpright(cameraRef.current, controlsRef.current);
                      requestRender();
                    }
                    setNavMode(mode);
                  }}
                  className={`inline-flex h-7 w-7 cursor-pointer items-center justify-center rounded border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                    navMode === mode
                      ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                      : "border-transparent text-bim-ink2 hover:bg-bim-surfaceAlt hover:text-bim-ink"
                  }`}
                >
                  <Icon className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />
                </button>
              </RichTooltip>
            ))}
          </div>
          {hasPinnedPivot && (
            <RichTooltip
              title={isTH ? "ยกเลิกจุดหมุนที่ปักไว้ (Pivot)" : "Clear Pinned Pivot"}
              description={isTH
                ? "กำลังล็อกจุดหมุน Pivot สีเขียวไว้ · กดเพื่อกลับไปหมุนตามชิ้นงานหรือจุดใต้เมาส์อัตโนมัติ"
                : "An explicit green pivot point is pinned. Click to return to automatic selection/cursor pivot."}
              hint={isTH ? "หรือกด Esc / Ctrl+กลาง บนพื้นที่ว่างเพื่อล้าง" : "Or press Esc / Ctrl+Middle on empty space to clear."}
            >
              <button
                type="button"
                onClick={clearPinnedPivot}
                className="inline-flex h-8 cursor-pointer items-center gap-1 rounded-md border border-emerald-600/40 bg-emerald-50 px-2 text-xs font-semibold text-emerald-800 shadow-xs transition-colors hover:border-emerald-600 hover:bg-emerald-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-emerald-600/40"
              >
                <Crosshair className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />
                <span>Pivot</span>
                <X className="h-3 w-3 shrink-0" strokeWidth={2.2} aria-hidden />
              </button>
            </RichTooltip>
          )}

          <SplitButton
            lang={lang}
            mainTooltip={{
              title: isTH ? "Section Box ตัดดูพื้นที่เกิดปัญหา" : "3D Section Box Clipping",
              description: isTH
                ? "เปิดกล่องตัดรอบหมุด Issue ครอบชิ้นงาน หรือครอบทั้งอาคาร"
                : "Clip surrounding geometry around the issue pin, elements, or whole building.",
              hint: isTH ? "คีย์ลัด: B · คลิกปุ่มตัวเลือก เพื่อเลือกระยะ" : "Shortcut: B · Open the options to pick box extent",
            }}
            label={`Section${formatSectionBoxToolbarSuffix(sectionBoxMode, hasSectionBoxOffsets(sectionBoxOffsets), isTH)}`}
            icon={<Scissors className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />}
            active={sectionBoxOn}
            selectedValue={
              sectionBoxOn && !hasSectionBoxOffsets(sectionBoxOffsets)
                ? sectionBoxMode
                : undefined
            }
            items={[
              { value: "1.5m", label: isTH ? "แคบรอบจุดชน (±1.5 m)" : "Tight Box (±1.5 m)" },
              { value: "3m", label: isTH ? "มาตรฐาน (±3.0 m)" : "Standard Box (±3.0 m)" },
              { value: "5m", label: isTH ? "บริบทรอบห้อง (±5.0 m)" : "Wide Context (±5.0 m)" },
              { value: "fit", label: isTH ? "ครอบพอดีชิ้นงาน (Fit)" : "Fit Issue Elements" },
              {
                value: "building",
                label: isTH ? "ครอบทั้งอาคาร (Building)" : "Whole Building",
                icon: <Building2 className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />,
                dividerBefore: true,
                tooltip: {
                  title: isTH ? "Section Box ครอบทั้งอาคาร" : "Whole Building Section Box",
                  description: isTH
                    ? "ครอบกรอบโมเดลทั้งอาคารเพื่อให้ลากตัดพื้น ผนัง หรือชั้นต่างๆ ได้อิสระ"
                    : "Wraps the Section Box around the entire building model so you can slice any floor or facade freely.",
                  hint: isTH ? "ลากขอบสีน้ำเงินบนโมเดลเพื่อตัดดูทีละส่วนได้" : "Drag the box faces to slice across the building.",
                },
              },
            ]}
            onMainClick={() => activateSectionBox(sectionBoxOn ? "off" : "3m")}
            onSelectItem={(v) => activateSectionBox(v as Exclude<SectionBoxMode, "off" | "pose">)}
            offLabel={isTH ? "ปิด Section Box" : "Turn Off Section Box"}
            onOffClick={() => activateSectionBox("off")}
          />

          <RichTooltip
            title={isTH ? "ไฮไลต์คู่ชน Clash Side A / Side B" : "Clash Pair Highlight (Side A / Side B)"}
            description={
              isTH
                ? "แสดงสีแดง (#DC2626) สำหรับชิ้นหลัก Side A และสีเขียว (#16A34A) สำหรับชิ้นคู่ชน Side B"
                : "Highlights Side A primary elements in Red and Side B secondary elements in Green."
            }
            hint={isTH ? "คีย์ลัด: กด H เพื่อสลับ เปิด/ปิด" : "Shortcut: Press H to toggle"}
          >
            <Button
              variant="toggle"
              active={highlightClashOn}
              size="sm"
              leftIcon={<Layers className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />}
              rightIcon={
                highlightClashOn ? (
                  <span className="inline-flex items-center gap-0.5">
                    <span className="h-2 w-2 rounded-full bg-[#DC2626]" />
                    <span className="h-2 w-2 rounded-full bg-[#16A34A]" />
                  </span>
                ) : undefined
              }
              onClick={() => setHighlightClashOn((v) => !v)}
            >
              <span>{isTH ? "ไฮไลต์" : "Highlight"}</span>
            </Button>
          </RichTooltip>

          <SplitButton
            lang={lang}
            mainTooltip={{
              title: isTH ? "แยกดูเฉพาะชิ้นงานของ Issue" : "Isolate Issue Elements",
              description: isTH
                ? "เลือก Dim เพื่อทำชิ้นอื่นโปร่งแสง หรือ Hide เพื่อซ่อนชิ้นงานอื่นทั้งหมดชั่วคราว"
                : "Dim surrounding geometry (ghost) or Hide non-issue elements completely.",
              hint: isTH ? "คีย์ลัด: I (สลับ) · Esc (รีเซ็ต)" : "Shortcut: I (Toggle) · Esc (Reset)",
            }}
            label={`Isolate${isolateOn ? (isolateMode === "hide" ? ": Hide" : ": Dim") : ""}`}
            icon={<Crosshair className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />}
            active={isolateOn}
            selectedValue={isolateOn ? isolateMode : undefined}
            items={[
              { value: "dim", label: isTH ? "Dim ชิ้นอื่น (โปร่งแสง)" : "Dim Others (Ghost)" },
              { value: "hide", label: isTH ? "Hide ซ่อนชิ้นอื่นทั้งหมด" : "Hide Others" },
            ]}
            onMainClick={() => setIsolateMode((m) => (m === "off" ? "dim" : "off"))}
            onSelectItem={(v) => setIsolateMode(v as "dim" | "hide")}
            offLabel={isTH ? "ปิด Isolate (แสดงปกติ)" : "Exit Isolate"}
            onOffClick={() => setIsolateMode("off")}
          />

          <SplitButton
            lang={lang}
            mainTooltip={{
              title: isTH ? "เครื่องมือวัด & Spot 3D" : "3D Measure & Spot Tools",
              description: isTH
                ? "สลับใช้ วัดระยะ 2 จุด, Spot Elevation (ระดับ Z) หรือ Spot Coordinate (พิกัด N/E/EL)"
                : "Switch between 2-point Distance, Spot Elevation (Z), and Spot Coordinate (N/E/EL).",
              hint: isTH ? "คีย์ลัด: M (วัดระยะ) · Esc (ออก)" : "Shortcut: M (Distance) · Esc (Exit)",
            }}
            label={
              measureTool === "elevation"
                ? "Spot Elevation"
                : measureTool === "coordinate"
                  ? "Spot Coordinate"
                  : isTH
                    ? "วัด (M)"
                    : "Measure"
            }
            icon={
              measureTool === "elevation" ? (
                <SpotElevationIcon className="h-3.5 w-3.5 shrink-0" />
              ) : measureTool === "coordinate" ? (
                <SpotCoordinateIcon className="h-3.5 w-3.5 shrink-0" />
              ) : (
                <Ruler className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
              )
            }
            active={anyMeasureActive}
            selectedValue={anyMeasureActive ? measureTool : undefined}
            items={[
              {
                value: "distance",
                label: isTH ? "วัดระยะ 2 จุด (Distance · M)" : "Measure Distance (2-pt · M)",
                icon: <Ruler className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />,
                tooltip: {
                  title: isTH ? "วัดระยะ 2 จุด" : "Measure Distance",
                  description: isTH
                    ? "คลิก 2 จุดบนพื้นผิวโมเดล 3D เพื่อวัดระยะเคลียร์เป็นเมตร"
                    : "Click two points on 3D geometry to measure distance in meters.",
                  hint: isTH ? "คีย์ลัด: กด M" : "Shortcut: Press M",
                },
              },
              {
                value: "elevation",
                label: "Spot Elevation",
                icon: <SpotElevationIcon className="h-3.5 w-3.5 shrink-0" />,
                tooltip: {
                  title: isTH ? "Spot Elevation (ระดับ Z)" : "Spot Elevation (Z Level)",
                  description: isTH
                    ? "วางเมาส์เพื่อดูระดับความสูง EL แบบเรียลไทม์ และคลิกเพื่อปักป้าย"
                    : "Hover any 3D surface for live Elevation readout and click to pin tag.",
                  hint: isTH ? "สลับหน่วย m/mm และคัดลอกค่าได้" : "Supports m/mm toggle and copy.",
                },
              },
              {
                value: "coordinate",
                label: "Spot Coordinate",
                icon: <SpotCoordinateIcon className="h-3.5 w-3.5 shrink-0" />,
                tooltip: {
                  title: isTH ? "Spot Coordinate (N/E/EL)" : "Spot Coordinate (N/E/EL)",
                  description: isTH
                    ? "วางเมาส์เพื่อดูค่าพิกัด 3 แกนบนโมเดล และคลิกเพื่อปักป้ายอ้างอิง"
                    : "Hover any 3D surface for live N/E/EL coordinates and click to pin.",
                  hint: isTH ? "สลับ N/E/EL ↔ X/Y/Z และคัดลอกค่าได้" : "Toggle N/E/EL ↔ X/Y/Z or copy.",
                },
              },
            ]}
            onMainClick={() => {
              if (anyMeasureActive) {
                clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
                setMeasurePts([]);
                setMeasureDistM(null);
                setMeasureTool("off");
                hideLiveSpotOverlay();
              } else {
                setMeasureTool(lastMeasureToolRef.current);
              }
            }}
            onSelectItem={(v) => {
              const next = v as Exclude<MeasureToolMode, "off">;
              lastMeasureToolRef.current = next;
              if (next !== "distance") {
                clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
                setMeasurePts([]);
                setMeasureDistM(null);
              }
              if (next === "distance") {
                hideLiveSpotOverlay();
              }
              setMeasureTool(next);
            }}
            offLabel={isTH ? "ปิดโหมดวัด (Esc)" : "Exit Measure Mode (Esc)"}
            onOffClick={() => {
              clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
              setMeasurePts([]);
              setMeasureDistM(null);
              setMeasureTool("off");
              hideLiveSpotOverlay();
            }}
          />

          <div ref={gridMenuRef} className="relative inline-flex h-8 items-center">
            <RichTooltip
              layout="contents"
              title={
                isTH
                  ? `แสดง/ซ่อน Grid & Dimension 3D (${ifcGridAxes.length} เส้น)`
                  : `Toggle 3D IFC Grid & Dimensions (${ifcGridAxes.length})`
              }
              description={
                isTH
                  ? "เปิดหรือปิดเส้นกริต หัวกริตแบบระนาบ CAD และระยะช่วงเสาจากไฟล์ .ifc"
                  : "Show or hide flat CAD IFC grid axes, 4-sided bubbles, and bay dimensions."
              }
              hint={isTH ? "กดปุ่ม ▾ ด้านขวาเพื่อปรับระยะช่วง หน่วย และระดับชั้นของ Grid" : "Click ▾ to configure dimensions, unit (m/mm), and datum level."}
            >
              <button
                type="button"
                aria-pressed={show3dGrids}
                aria-label={isTH ? `Grids (${ifcGridAxes.length})` : `Grids (${ifcGridAxes.length})`}
                onClick={() => setShow3dGrids((v) => !v)}
                className={`inline-flex h-8 cursor-pointer items-center gap-1 rounded-l-md border border-r-0 px-2 text-xs transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                  show3dGrids
                    ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                    : "border-bim-lineStrong bg-bim-surface font-semibold text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink"
                }`}
              >
                <Grid3x3 className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />
                <span className="hidden xl:inline">Grids</span>
              </button>
            </RichTooltip>
            <RichTooltip
              layout="contents"
              align="right"
              title={isTH ? "ตั้งค่า Grid & Dimension 3D" : "3D Grid & Dimension Settings"}
              description={isTH ? "เลือกการแสดงระยะช่วงเสา หน่วย m/mm และระดับความสูงของระนาบ Grid" : "Configure bay/total dimensions, m/mm unit, and Grid datum level."}
              hint={isTH ? "กด Esc เพื่อปิดเมนู" : "Press Esc to close."}
            >
              <button
                type="button"
                aria-haspopup="dialog"
                aria-expanded={gridMenuOpen}
                aria-label={isTH ? "ตัวเลือก Grid และ Dimension" : "Grid & Dimension options"}
                onClick={() => setGridMenuOpen((v) => !v)}
                className={`inline-flex h-8 w-5 cursor-pointer items-center justify-center rounded-r-md border transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                  show3dGrids
                    ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark hover:bg-sky-200/60"
                    : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-ink"
                }`}
              >
                <ChevronDown
                  size={12}
                  strokeWidth={2.2}
                  aria-hidden
                  className={`transition-transform duration-150 ${gridMenuOpen ? "rotate-180" : ""}`}
                />
              </button>
            </RichTooltip>

            {gridMenuOpen && (
              <div
                role="dialog"
                aria-label={isTH ? "ตั้งค่า Grid 3D" : "3D Grid Settings"}
                className="absolute right-0 top-[calc(100%+6px)] z-40 w-64 rounded-lg border border-bim-lineStrong bg-white/95 p-2.5 text-xs shadow-xl backdrop-blur-md"
              >
                <div className="space-y-2.5">
                  <div>
                    <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                      {isTH ? "ระยะช่วงเสา (Dimensions)" : "Grid Dimensions"}
                    </div>
                    <div className="flex flex-wrap gap-1">
                      {(
                        [
                          ["both", isTH ? "ช่วง + รวม" : "Bay + Total"],
                          ["bay", isTH ? "ช่วงเสา" : "Bay Only"],
                          ["off", isTH ? "ปิด" : "Off"],
                        ] as const
                      ).map(([modeKey, modeLbl]) => {
                        const active = gridDimMode === modeKey;
                        return (
                          <button
                            key={modeKey}
                            type="button"
                            onClick={() => setGridDimMode(modeKey)}
                            className={`h-7 cursor-pointer rounded-md border px-2 text-[11px] font-semibold transition-colors ${
                              active
                                ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                                : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt"
                            }`}
                          >
                            {modeLbl}
                          </button>
                        );
                      })}
                    </div>
                  </div>

                  <div>
                    <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                      {isTH ? "หน่วยระยะ (Unit)" : "Dimension Unit"}
                    </div>
                    <div className="flex gap-1">
                      {(
                        [
                          ["m", "m (8.00 m)"],
                          ["mm", "mm (8,000)"],
                        ] as const
                      ).map(([unitKey, unitLbl]) => {
                        const active = gridDimUnit === unitKey;
                        return (
                          <button
                            key={unitKey}
                            type="button"
                            onClick={() => setGridDimUnit(unitKey)}
                            className={`h-7 cursor-pointer rounded-md border px-2 font-mono text-[11px] font-semibold tabular-nums transition-colors ${
                              active
                                ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                                : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt"
                            }`}
                          >
                            {unitLbl}
                          </button>
                        );
                      })}
                    </div>
                  </div>

                  {ifcStoreys.length > 0 && (
                    <div>
                      <div className="mb-1 text-[9.5px] font-bold uppercase tracking-wider text-bim-ink3">
                        {isTH ? "ระดับอ้างอิง Grid (Level)" : "Grid Datum Level"}
                      </div>
                      <div className="flex max-h-32 flex-wrap gap-1 overflow-y-auto pr-0.5">
                        <button
                          type="button"
                          onClick={() => setGridElevationOverride(null)}
                          className={`h-7 cursor-pointer rounded-md border px-2 text-[10.5px] font-semibold transition-colors ${
                            gridElevationOverride === null
                              ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                              : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt"
                          }`}
                        >
                          {isTH ? "อัตโนมัติ" : "Auto"}
                        </button>
                        {[...ifcStoreys]
                          .sort((a, b) => a.elevationMeters - b.elevationMeters)
                          .map((st) => {
                            const active =
                              gridElevationOverride !== null &&
                              Math.abs(gridElevationOverride - st.elevationMeters) < 1e-4;
                            const sign = st.elevationMeters >= 0 ? "+" : "";
                            return (
                              <button
                                key={st.expressId}
                                type="button"
                                onClick={() => setGridElevationOverride(st.elevationMeters)}
                                className={`h-7 cursor-pointer rounded-md border px-2 text-[10.5px] font-semibold transition-colors ${
                                  active
                                    ? "border-bim-brand bg-bim-brandSoft font-bold text-bim-brandDark"
                                    : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt"
                                }`}
                              >
                                {st.name} ({sign}{st.elevationMeters.toFixed(2)}m)
                              </button>
                            );
                          })}
                      </div>
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>

          <div className={`inline-flex h-8 items-center overflow-hidden rounded-md border text-xs font-semibold transition-colors ${
            showPushpins
              ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
              : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
          }`}>
            <RichTooltip
              layout="contents"
              title={isTH ? "แสดง/ซ่อนหมุด 3D (Pushpins)" : "Show / Hide 3D Pushpins"}
              description={isTH
                ? `เปิดหรือปิดการแสดงหมุดประเด็นบนโมเดล 3D (${pinSettings.shape} · ${pinSettings.size})`
                : `Toggle 3D issue pushpin markers (${pinSettings.shape} · ${pinSettings.size}).`}
              hint={isTH ? "คลิกไอคอนตั้งค่าด้านขวาเพื่อปรับรูปทรง/สีหมุด" : "Click the settings icon to customize pin style and colors."}
            >
              <button
                type="button"
                aria-pressed={showPushpins}
                aria-label={isTH ? "แสดง/ซ่อนหมุด 3D" : "Toggle 3D Pushpins"}
                onClick={() => setShowPushpins((v) => !v)}
                className="inline-flex h-full cursor-pointer items-center gap-1 px-2 transition-colors hover:bg-black/5 focus-visible:outline-none"
              >
                <MapPin className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} aria-hidden />
                <span className="hidden xl:inline">{isTH ? "หมุด" : "Pins"}</span>
              </button>
            </RichTooltip>
            <RichTooltip
              layout="contents"
              title={isTH ? "ตั้งค่าการแสดงผลหมุด 3D" : "Configure 3D Pushpins"}
              description={isTH
                ? "เปิดหน้าต่างเลือกรูปทรง ขนาด ป้ายเลข ระยะซ่อน และสีหมุดตามสถานะ"
                : "Customize pushpin shape, size, number format, render distance, and status colors."}
              hint={isTH ? "ตั้งค่าได้ทั้งที่นี่และในแท็บตั้งค่าอาคาร" : "Also available in Building Settings › 3D Pushpins."}
            >
              <button
                type="button"
                aria-label={isTH ? "ตั้งค่าหมุด 3D" : "3D Pushpin Settings"}
                onClick={() => setPinSettingsModalOpen(true)}
                className="inline-flex h-full w-6 cursor-pointer items-center justify-center border-l border-current/20 transition-colors hover:bg-black/5 focus-visible:outline-none"
              >
                <SlidersHorizontal className="h-3 w-3 shrink-0" strokeWidth={2} aria-hidden />
              </button>
            </RichTooltip>
          </div>

          <span className="mx-0.5 h-4 w-px bg-bim-line" aria-hidden="true" />

          <RichTooltip
            title={isTH ? "บินกล้องไปยังจุดเกิด Issue" : "Focus Camera on Issue"}
            description={
              isTH
                ? "เลื่อนกล้องเข้าหาตำแหน่งหมุด 3D ของ Issue ที่กำลังเลือกอยู่"
                : "Smoothly flies the 3D camera directly to the selected issue pin."
            }
            hint={isTH ? "คีย์ลัด: กด F" : "Shortcut: Press F"}
            align="right"
          >
            <Button
              variant="secondary"
              size="sm"
              className="w-8 !px-0"
              aria-label={isTH ? "Focus Issue (F)" : "Focus Issue (F)"}
              disabled={!selectedIssue || selectedIssue.pinMetersX == null || selectedIssue.pinMetersY == null}
              onClick={handleFocusIssue}
            >
              <MapPin className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
            </Button>
          </RichTooltip>

          {selectedIssue?.cameraPose && (
            <RichTooltip
              title={isTH ? "มุมกล้องที่ Navisworks บันทึกไว้" : "Jump to Navisworks CameraPose"}
              description={
                isTH
                  ? "กู้คืนมุมมองและจุดเล็งกล้องเดียวกับภาพต้นฉบับใน Navisworks"
                  : "Restores exact saved Navisworks camera eye and direction vectors."
              }
              align="right"
              hint={isTH ? "ใช้ได้เมื่อประเด็นมีมุมกล้องที่บันทึกจาก Navisworks" : "Available when the issue has a saved Navisworks camera."}
            >
              <Button
                variant="secondary"
                size="sm"
                className="w-8 !px-0"
                aria-label={isTH ? "มุมกล้อง Navisworks" : "Navisworks Camera"}
                onClick={handleRestoreNavisCamera}
              >
                <Video className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
              </Button>
            </RichTooltip>
          )}

          <RichTooltip
            title={isTH ? "ซูมเต็มโมเดลทั้งหมด" : "Zoom All (Fit Model)"}
            description={
              isTH
                ? "ขยายกล้องให้เห็นโมเดลทั้งหมดในหน้าจอ (กดปุ่มกลางเมาส์ 2 ครั้งได้)"
                : "Frame all visible federated models in the viewport."
            }
            hint={isTH ? "คีย์ลัด: Home" : "Shortcut: Home"}
            align="right"
          >
            <Button
              variant="secondary"
              size="sm"
              className="w-8 !px-0"
              aria-label={isTH ? "Zoom All (Home)" : "Zoom All (Home)"}
              onClick={handleZoomExtents}
            >
              <Maximize2 className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
            </Button>
          </RichTooltip>
        </div>
      </div>

      {ifcError && (
        <div
          role="alert"
          className="flex shrink-0 items-center justify-between gap-2 border-b border-bim-danger/30 bg-bim-dangerSoft px-3 py-1.5 text-xs font-medium text-bim-danger"
        >
          <span>{ifcError}</span>
          <div className="flex shrink-0 items-center gap-1.5">
            {failedModelIds.length > 0 && (
              <RichTooltip layout="contents" title={isTH ? "ลองโหลดโมเดลอีกครั้ง" : "Retry failed models"}
                description={isTH ? "ลองโหลดเฉพาะโมเดลที่โหลดไม่สำเร็จอีกครั้ง" : "Retry the models that failed to load."}
                hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                <button
                  type="button"
                  onClick={() => retryFailedModels()}
                  className="inline-flex cursor-pointer items-center gap-1 rounded border border-bim-danger/40 bg-white px-2 py-0.5 text-[11px] font-bold text-bim-danger hover:bg-bim-danger hover:text-white"
                >
                  <RefreshCw className="h-3 w-3 shrink-0" strokeWidth={2} />
                  <span>{isTH ? "ลองโหลดใหม่" : "Retry"}</span>
                </button>
              </RichTooltip>
            )}
            <RichTooltip layout="contents" title={isTH ? "ปิดข้อความ" : "Dismiss message"}
              description={isTH ? "ซ่อนข้อความนี้" : "Hide this message."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button aria-label={isTH ? "ปิดข้อความ" : "Dismiss message"}
                type="button"
                onClick={() => setIfcError("")}
                className="shrink-0 cursor-pointer rounded px-1.5 py-0.5 font-bold hover:bg-white/70"
              >
                <X className="h-3.5 w-3.5" strokeWidth={2.2} />
              </button>
            </RichTooltip>
          </div>
        </div>
      )}

      {/* Model Visibility + Camera Presets Strip */}
      <div className="flex shrink-0 flex-nowrap items-center justify-between gap-x-2 gap-y-1 overflow-x-auto border-b border-bim-line bg-white px-2 py-1 text-[11px] max-lg:whitespace-nowrap max-lg:[scrollbar-width:none] max-lg:[&::-webkit-scrollbar]:hidden lg:flex-wrap lg:overflow-visible">
        <div className="flex min-w-0 items-center gap-1 max-lg:shrink-0 max-lg:[&>*]:shrink-0 lg:max-w-full lg:flex-wrap">
          {federatedModels.length === 0 && (
            <span className="text-[11px] font-medium text-bim-ink3">
              {isTH ? "ยังไม่มีโมเดล 3D ในอาคารนี้" : "No 3D models in this building"}
            </span>
          )}
          {(() => {
            const compactLabels = formatCompactModelLabels(federatedModels.map((item) => item.name));
            return federatedModels.map((m, modelIdx) => {
            const canEditPill = allowManageModels && m.sourceKind !== "demo" && m.id !== "demo-federated";
            const menuOpen = modelPillMenuId === m.id;
            const isModelLoading = loadingModelId === m.id;
            const isModelFailed = failedModelIds.includes(m.id);
            const compactName = compactLabels[modelIdx] || m.name;
            const modelLabel = `${m.name} (${[m.discipline || "FEDERATED", m.versionTag].filter(Boolean).join(" · ")})`;
            return (
              <div key={m.id} data-model-pill-menu="true" className="relative inline-flex min-w-0 max-w-full items-center">
                <div
                  className={`inline-flex h-6 min-w-0 max-w-full items-stretch rounded-md ring-1 ring-inset transition-colors ${
                    isModelFailed
                      ? "bg-bim-dangerSoft text-bim-danger ring-bim-danger/60"
                      : m.visible
                        ? "bg-bim-successSoft text-bim-success ring-bim-success/50"
                        : "bg-bim-surfaceAlt text-bim-ink3 ring-bim-line"
                  }`}
                >
                  <RichTooltip layout="contents" title={modelLabel}
                    description={isTH ? "สลับการแสดงโมเดลนี้ในมุมมอง 3D" : "Toggle this model’s visibility in the viewport."} hint={isTH ? "คลิกชื่อโมเดลอีกครั้งเพื่อกลับสู่สถานะเดิม" : "Click the model name again to restore the previous state."}>
                    <button
                      type="button"
                      onClick={() => onToggleModelVisible(m.id)}
                      aria-label={modelLabel}
                      aria-pressed={m.visible}
                      className="inline-flex min-w-0 max-w-[96px] cursor-pointer items-center gap-1 rounded-sm px-1.5 text-[11px] font-bold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50 lg:max-w-[130px]"
                    >
                      {isModelLoading ? (
                        <Loader2 className="h-3 w-3 shrink-0 text-bim-brand motion-safe:animate-spin" strokeWidth={2.1} />
                      ) : m.visible ? (
                        <Eye className="h-3 w-3 shrink-0" strokeWidth={1.9} />
                      ) : (
                        <EyeOff className="h-3 w-3 shrink-0" strokeWidth={1.9} />
                      )}
                      <span className="truncate">{compactName}</span>
                      {m.versionTag && (
                        <span className="hidden shrink-0 rounded bg-white/80 px-0.5 font-mono text-[9.5px] font-bold tabular-nums text-bim-ink2 sm:inline">
                          {m.versionTag}
                        </span>
                      )}
                    </button>
                  </RichTooltip>
                  {isModelFailed && (
                    <RichTooltip layout="contents" title={isTH ? `ลองโหลดโมเดล ${m.name} ใหม่` : `Retry loading ${m.name}`}
                      description={isTH ? "ลองโหลดโมเดลนี้เข้ามุมมอง 3D อีกครั้ง" : "Retry loading the model into the viewport."} hint={isTH ? "ตัวบ่งชี้การโหลดจะแสดงขณะลองใหม่" : "A loading indicator shows the retry progress."}>
                      <button
                        type="button"
                        onClick={(ev) => {
                          ev.stopPropagation();
                          retryFailedModels(m.id);
                        }}
                        aria-label={isTH ? `ลองโหลดโมเดล ${m.name} ใหม่` : `Retry loading ${m.name}`}
                        className="inline-flex w-6 shrink-0 cursor-pointer items-center justify-center border-l border-current/20 transition-colors hover:bg-black/5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50"
                      >
                        <RefreshCw className="h-3 w-3 shrink-0" strokeWidth={2.2} />
                      </button>
                    </RichTooltip>
                  )}
                  {canEditPill && (
                    <RichTooltip layout="contents" title={isTH ? "ตัวเลือกโมเดล" : "Model options"}
                      description={isTH ? "เปิดคำสั่งสำหรับโมเดลที่เลือก" : "Open actions for the selected model."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        onClick={(ev) => {
                          ev.stopPropagation();
                          setModelPillMenuId((cur) => (cur === m.id ? null : m.id));
                        }}
                        aria-label={isTH ? `ตัวเลือกโมเดล ${m.name}` : `Model options for ${m.name}`}
                        aria-haspopup="menu"
                        aria-expanded={menuOpen}
                        className="inline-flex w-6 shrink-0 cursor-pointer items-center justify-center rounded-r-sm border-l border-current/20 transition-colors hover:bg-black/5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50"
                      >
                        <MoreVertical className="h-3 w-3 shrink-0" strokeWidth={2} />
                      </button>
                    </RichTooltip>
                  )}
                </div>

                {menuOpen && canEditPill && (
                  <ViewportToolbarMenu
                    role="menu"
                    onDismiss={closeModelPillMenu}
                    className="w-52 rounded-lg border border-bim-lineStrong bg-bim-surface py-1 text-xs shadow-lg lg:left-0 lg:top-full lg:mt-1 lg:overflow-hidden"
                  >
                    <RichTooltip layout="contents" title={isTH ? "แทนที่โมเดล" : "Replace model"}
                      description={isTH ? "เลือกไฟล์ใหม่เพื่อแทนที่โมเดลนี้" : "Choose a replacement file for this model."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        role="menuitem"
                        onClick={() => {
                          setModelPillMenuId(null);
                          setModelModalState({
                            open: true,
                            mode: "replace",
                            targetId: m.id,
                          });
                        }}
                        className="flex w-full cursor-pointer items-center gap-2 px-3 py-1.5 text-left font-semibold text-bim-ink hover:bg-bim-brandSoft hover:text-bim-brandDark"
                      >
                        <RefreshCw className="h-3.5 w-3.5 shrink-0 text-bim-warn" strokeWidth={2} />
                        <span>{isTH ? "แทนที่โมเดลนี้..." : "Replace this model..."}</span>
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "การแสดงโมเดล" : "Model visibility"}
                      description={isTH ? "แสดงหรือซ่อนโมเดลนี้ในมุมมอง" : "Show or hide this model in the viewport."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        role="menuitem"
                        onClick={() => {
                          setModelPillMenuId(null);
                          onToggleModelVisible(m.id);
                        }}
                        className="flex w-full cursor-pointer items-center gap-2 px-3 py-1.5 text-left font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
                      >
                        {m.visible ? (
                          <EyeOff className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                        ) : (
                          <Eye className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                        )}
                        <span>
                          {m.visible
                            ? isTH
                              ? "ซ่อนโมเดลชั่วคราว"
                              : "Hide model"
                            : isTH
                              ? "แสดงโมเดล"
                              : "Show model"}
                        </span>
                      </button>
                    </RichTooltip>
                    <RichTooltip layout="contents" title={isTH ? "ลบโมเดล" : "Delete model"}
                      description={isTH ? "นำโมเดลนี้ออกจากอาคาร" : "Remove this model from the building."}
                      hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                      <button
                        type="button"
                        role="menuitem"
                        onClick={() => void handleDeleteModelEntry(m)}
                        className="flex w-full cursor-pointer items-center gap-2 border-t border-bim-line px-3 py-1.5 text-left font-semibold text-bim-danger hover:bg-bim-dangerSoft"
                      >
                        <Trash2 className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
                        <span>{isTH ? "ลบโมเดลออกจากอาคาร" : "Remove from building"}</span>
                      </button>
                    </RichTooltip>
                  </ViewportToolbarMenu>
                )}
              </div>
            );
            });
          })()}
          {hiddenElementKeys.length > 0 && (
            <RichTooltip layout="contents" title={isTH ? "แสดงชิ้นงานที่ถูกซ่อนทั้งหมด (Esc)" : "Unhide all hidden elements (Esc)"}
              description={isTH ? "แสดงชิ้นงานทั้งหมดที่ซ่อนไว้ในมุมมองนี้" : "Restore every element hidden in this viewport."} hint={isTH ? "คีย์ลัด Esc" : "Shortcut: Esc."}>
              <button
                type="button"
                onClick={() => setHiddenElementKeys([])}
                aria-label={isTH ? "แสดงชิ้นงานที่ถูกซ่อนทั้งหมด (Esc)" : "Unhide all hidden elements (Esc)"}
                className="inline-flex h-6 cursor-pointer items-center gap-1 rounded border border-bim-warn bg-bim-warnSoft px-1.5 text-[11px] font-bold text-bim-warn transition-colors hover:bg-bim-surfaceAlt focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50"
              >
                <RotateCcw className="h-3 w-3 shrink-0" strokeWidth={2} />
                <span>
                  {isTH ? "แสดงที่ซ่อนทั้งหมด" : "Unhide All"} ({hiddenElementKeys.length})
                </span>
              </button>
            </RichTooltip>
          )}
        </div>

        <div className="hidden flex-wrap items-center gap-1 lg:flex">
          {(["iso", "top", "front"] as const).map((preset) => (
            <RichTooltip layout="contents" key={preset} title={isTH ? `มุมมอง ${preset}` : `${preset} view`}
              description={isTH ? "เปลี่ยนกล้องเป็นมุมมองสำเร็จรูปนี้" : "Move the camera to this preset view."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                onClick={() => handleCameraPreset(preset)}
                className="h-6 cursor-pointer rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold capitalize text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50"
              >
                {preset}
              </button>
            </RichTooltip>
          ))}
          <RichTooltip layout="contents" title={isTH ? "ดัชนีชิ้นงาน" : "Element index"}
            description={isTH ? "แสดงหรือซ่อนดัชนีชิ้นงานของโมเดล" : "Show or hide the model element index."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => setShowOriginCalib(!showOriginCalib)}
              className={`inline-flex h-6 cursor-pointer items-center gap-1 rounded border px-1.5 text-[11px] font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50 ${
                showOriginCalib
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-lineStrong bg-bim-surface text-bim-ink2 hover:border-bim-brand hover:bg-bim-surfaceAlt"
              }`}
            >
              <Compass className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
              <span>Origin</span>
            </button>
          </RichTooltip>
          <RichTooltip layout="contents" title={isTH ? "ส่งออก .bimfrag" : "Export .bimfrag"}
            description={isTH ? "ดาวน์โหลดโมเดลปัจจุบันเป็นไฟล์ .bimfrag" : "Download the current model as a .bimfrag file."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={handleExportBimfrag}
              className="inline-flex h-6 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-1.5 text-[11px] font-semibold text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-surfaceAlt hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-bim-brand/50"
            >
              <Database className="h-3.5 w-3.5 shrink-0" strokeWidth={1.9} />
              <span>Index</span>
            </button>
          </RichTooltip>
        </div>
      </div>

      {showOriginCalib && (
        <div className="flex shrink-0 flex-wrap items-center gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[11px]">
          <label className="flex items-center gap-1 font-bold text-bim-ink">
            {isTH ? "จุดกำเนิด" : "Origin offset"}
            <select value={originModel?.id ?? ""} disabled={originSaving} onChange={event => {
              setOriginModelId(event.target.value);
              setOriginDraft(null);
              setOriginError("");
            }} className="h-8 max-w-44 rounded border border-bim-lineStrong bg-white px-2">
              <option value="">{isTH ? "อาคาร" : "Building"}</option>
              {federatedModels.filter(model => model.sourceKind !== "demo").map(model =>
                <option key={model.id} value={model.id}>{model.name}</option>)}
            </select>
          </label>
          {(["x", "y", "z", "rotDeg"] as const).map((k) => (
            <label key={k} className="flex items-center gap-1">
              <span>{k === "rotDeg" ? "θ°" : `Δ${k.toUpperCase()}(m)`}</span>
              <input
                type="number"
                step={k === "rotDeg" ? 1 : 0.5}
                value={displayedOrigin[k]}
                disabled={!canEditOrigin || originSaving || Boolean(originModel && !onChangeModelOriginOffset)}
                onChange={event => {
                  const value = event.target.valueAsNumber;
                  if (!Number.isFinite(value)) return;
                  const next = { ...displayedOrigin, [k]: value };
                  if (originModel) setOriginDraft(next);
                  else onChangeOriginOffset(next);
                }}
                className="h-6 w-16 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
              />
            </label>
          ))}
          {originModel && canEditOrigin && onChangeModelOriginOffset && (
            <ClashButton lang={lang} label={["Save offset", "บันทึกออฟเซ็ต"]}
              description={["Save the origin for this file.", "บันทึกจุดกำเนิดของไฟล์นี้"]}
              disabled={!originDraft || originSaving} onClick={() => void saveModelOrigin(originDraft)} />
          )}
          {originModel && canEditOrigin && onChangeModelOriginOffset && (
            <ClashButton lang={lang} label={["Use building offset", "ใช้ค่าอาคาร"]}
              description={["Remove this model’s override.", "ล้างค่าเฉพาะโมเดลเพื่อใช้ค่าของอาคาร"]}
              disabled={originSaving || (!originModel.originOffset && !originDraft)}
              onClick={() => void saveModelOrigin(null)} />
          )}
          {!originModel && canEditOrigin && <RichTooltip layout="contents" title={isTH ? "รีเซ็ตจุดกำเนิด" : "Reset origin"}
            description={isTH ? "คืนค่าออฟเซ็ตจุดกำเนิดเป็นค่าเริ่มต้น" : "Restore the default origin offset."}
            hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
            <button
              type="button"
              onClick={() => onChangeOriginOffset(DEFAULT_ORIGIN_OFFSET)}
              className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[10.5px] font-semibold"
            >
              Reset
            </button>
          </RichTooltip>}
          {originError && <span role="alert" className="text-bim-danger">{originError}</span>}
        </div>
      )}

      {/* WebGL2 Canvas + Synchronized 3D Issue Pushpin Overlay */}
      <div className="relative min-h-0 flex-1 overflow-hidden bg-[#DCE7F3] lg:min-h-[280px]">
        <div
          ref={mountRef}
          onClick={handleCanvasClick}
          onContextMenuCapture={(e) => {
            if (placing) {
              e.preventDefault();
              e.stopPropagation();
              setPinPlacementActive(false);
              hideHoverPinOverlay();
            }
          }}
          onPointerEnter={
            placing || spotToolActive
              ? () => {
                  mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null;
                }
              : undefined
          }
          onPointerMove={
            placing
              ? (e) => {
                  const rect =
                    mountRectRef.current ??
                    (mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null);
                  if (rect && hoverPinElRef.current && hoverPinHasHitRef.current) {
                    const lx = e.clientX - rect.left;
                    const ly = e.clientY - rect.top;
                    hoverPinElRef.current.style.transform = `translate3d(${lx}px, ${ly}px, 0) translate(-50%, -100%)`;
                  }
                  hoverPinPendingClientRef.current = { x: e.clientX, y: e.clientY };
                  if (hoverPinRafRef.current !== null) return;
                  hoverPinRafRef.current = requestAnimationFrame(() => {
                    hoverPinRafRef.current = null;
                    const pt = hoverPinPendingClientRef.current;
                    if (!pt) return;
                    const prevPt = hoverPinLastRaycastRef.current;
                    if (
                      prevPt &&
                      Math.abs(pt.x - prevPt.x) < 1.5 &&
                      Math.abs(pt.y - prevPt.y) < 1.5
                    ) {
                      return;
                    }
                    hoverPinLastRaycastRef.current = pt;
                    const h = raycastSurfaceAtClient(pt.x, pt.y);
                    const boxRect =
                      mountRectRef.current ??
                      (mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null);
                    if (h && boxRect) {
                      hoverPinHasHitRef.current = true;
                      const lx = pt.x - boxRect.left;
                      const ly = pt.y - boxRect.top;
                      if (hoverPinElRef.current) {
                        hoverPinElRef.current.style.transform = `translate3d(${lx}px, ${ly}px, 0) translate(-50%, -100%)`;
                        hoverPinElRef.current.style.opacity = "1";
                      }
                      if (hoverPinCoordsElRef.current) {
                        const bimPt = fromScenePoint(h.point, originOffset);
                        hoverPinCoordsElRef.current.textContent = `${bimPt.x.toFixed(3)}, ${bimPt.y.toFixed(3)}, ${bimPt.z.toFixed(3)} m`;
                      }
                      if (previewPinMeshRef.current) {
                        previewPinMeshRef.current.position.copy(h.point);
                        previewPinMeshRef.current.visible = true;
                        requestRender();
                      }
                    } else {
                      hoverPinHasHitRef.current = false;
                      if (hoverPinElRef.current) {
                        hoverPinElRef.current.style.opacity = "0";
                      }
                      if (hoverPinCoordsElRef.current) {
                        hoverPinCoordsElRef.current.textContent = "";
                      }
                      if (previewPinMeshRef.current && !draftPinPointRef.current && previewPinMeshRef.current.visible) {
                        previewPinMeshRef.current.visible = false;
                        requestRender();
                      }
                    }
                  });
                }
              : spotToolActive
                ? (e) => {
                    liveSpotPendingClientRef.current = { x: e.clientX, y: e.clientY };
                    if (liveSpotRafRef.current !== null) return;
                    liveSpotRafRef.current = requestAnimationFrame(() => {
                      liveSpotRafRef.current = null;
                      const pt = liveSpotPendingClientRef.current;
                      if (!pt) return;
                      const prevPt = liveSpotLastRaycastRef.current;
                      if (
                        prevPt &&
                        Math.abs(pt.x - prevPt.x) < 1.5 &&
                        Math.abs(pt.y - prevPt.y) < 1.5
                      ) {
                        return;
                      }
                      liveSpotLastRaycastRef.current = pt;
                      const h = raycastSurfaceAtClient(pt.x, pt.y);
                      const boxRect =
                        mountRectRef.current ??
                        (mountRectRef.current = mountRef.current?.getBoundingClientRect() ?? null);
                      if (h && boxRect) {
                        const lx = pt.x - boxRect.left;
                        const ly = pt.y - boxRect.top;
                        const bimPt = fromScenePoint(h.point, originRef.current);
                        const kind = measureToolRef.current === "coordinate" ? "coordinate" : "elevation";
                        const mainTxt = formatSpotMainText(
                          kind,
                          bimPt,
                          spotUnitRef.current,
                          spotNotationRef.current
                        );
                        const ud = h.object.userData as {
                          isBatched?: boolean;
                          elementRanges?: BatchedElementRange[];
                          pickRanges?: BatchedElementRange[];
                          ifcType?: string;
                          name?: string;
                        };
                        let elemLabel: string | undefined;
                        if (ud.isBatched && ud.elementRanges && h.faceIndex != null) {
                          const match = findElementRangeByFaceIndex(ud.pickRanges ?? ud.elementRanges, h.faceIndex);
                          elemLabel = match?.name || match?.ifcType || undefined;
                        } else {
                          elemLabel = ud.name || ud.ifcType || undefined;
                        }
                        const relStorey = formatRelativeStoreyElevation(
                          bimPt.z,
                          ifcStoreys,
                          spotUnitRef.current
                        );
                        const { gridLocation } = spatialLocation(bimPt, ifcStoreys, ifcGridAxes);
                        const subTxt = [elemLabel, relStorey, gridLocation].filter(Boolean).join(" · ");

                        if (liveSpotElRef.current) {
                          liveSpotElRef.current.style.left = `${Math.round(lx)}px`;
                          liveSpotElRef.current.style.top = `${Math.round(ly)}px`;
                          liveSpotElRef.current.style.opacity = "1";
                        }
                        if (liveSpotMainElRef.current) {
                          liveSpotMainElRef.current.textContent = mainTxt;
                        }
                        if (liveSpotSubElRef.current) {
                          liveSpotSubElRef.current.textContent = subTxt;
                        }
                      } else if (liveSpotElRef.current) {
                        liveSpotElRef.current.style.opacity = "0";
                      }
                    });
                  }
                : undefined
          }
          onPointerLeave={
            placing
              ? () => {
                  hideHoverPinOverlay();
                }
              : spotToolActive
                ? () => {
                    hideLiveSpotOverlay();
                  }
                : undefined
          }
          className={`h-full w-full ${placing || anyMeasureActive ? "cursor-crosshair" : "cursor-default"}`}
        />

        {webglContextLost && (
          <div
            role="alert"
            className="absolute inset-0 z-40 flex items-center justify-center bg-white/90 p-6 backdrop-blur-md"
          >
            <div className="w-full max-w-md rounded-xl border border-bim-line bg-bim-surface p-5 text-center shadow-lg">
              <div className="mx-auto mb-3 flex h-11 w-11 items-center justify-center rounded-full bg-bim-warnSoft text-bim-warn">
                <AlertTriangle className="h-5 w-5" strokeWidth={2} aria-hidden />
              </div>
              <h3 className="text-sm font-bold text-bim-ink">
                {isTH ? "กราฟิก 3D (WebGL) ถูกหยุดชั่วคราว" : "3D WebGL context was interrupted"}
              </h3>
              <p className="mt-1.5 text-xs leading-relaxed text-bim-ink2">
                {isTH
                  ? "เบราว์เซอร์หรือหน่วยความจำการ์ดจอได้รีเซ็ตบริบท WebGL เพื่อลดโหลด กดปุ่มด้านล่างเพื่อสร้างฉาก 3D และโหลดโมเดลกลับเข้าสู่มุมมอง"
                  : "The browser or GPU reset the WebGL rendering context. Reload the 3D scene below to restore the viewport and loaded models."}
              </p>
              <div className="mt-4 flex justify-center">
                <RichTooltip
                  layout="contents"
                  title={isTH ? "โหลดฉาก 3D ใหม่" : "Reload 3D viewport"}
                  description={isTH ? "สร้าง WebGL context ใหม่และกู้คืนโมเดล 3D ในอาคารนี้" : "Re-initialize WebGL rendering and reload models for this building."}
                  hint={isTH ? "คลิกเพื่อกู้คืนมุมมอง 3D" : "Click to restore the 3D viewport."}
                >
                  <button
                    type="button"
                    onClick={() => setSceneReloadNonce((n) => n + 1)}
                    className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg bg-[#0369A1] px-4 text-xs font-semibold text-white transition-colors hover:bg-[#075985] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#0369A1]/40 focus-visible:ring-offset-1"
                  >
                    <RefreshCw className="h-3.5 w-3.5" strokeWidth={2} aria-hidden />
                    <span>{isTH ? "โหลดฉาก 3D ใหม่" : "Reload 3D Scene"}</span>
                  </button>
                </RichTooltip>
              </div>
            </div>
          </div>
        )}

        {placing && (
          <div
            ref={hoverPinElRef}
            className="pointer-events-none absolute left-0 top-0 z-20 will-change-transform"
            style={{ opacity: 0, transform: "translate3d(-9999px, -9999px, 0) translate(-50%, -100%)" }}
          >
            <div className="flex flex-col items-center">
              <div className="rounded-full border-2 border-white bg-[#0369A1] p-1 text-white shadow-md">
                <MapPin className="h-4 w-4" strokeWidth={2.2} />
              </div>
              <span className="mt-0.5 h-2 w-2 rounded-full border border-white bg-[#0369A1] shadow" />
            </div>
          </div>
        )}
        {placing && <div className="pointer-events-none absolute left-2 top-2 rounded border border-slate-200 bg-white/95 px-2.5 py-1.5 text-xs font-medium text-slate-700 shadow-sm backdrop-blur-sm">{isTH?"คลิกผิวโมเดลเพื่อวางหมุด · Esc หรือคลิกขวาเพื่อยกเลิก":"Click a surface to place a pin · Esc or right-click to cancel"} <span ref={hoverPinCoordsElRef} className="ml-1 font-mono text-[11px] tabular-nums text-sky-700" /></div>}
        {pinError && <p role="alert" className={`absolute bottom-1 bg-white ${hasMobileIssueBar ? "max-lg:bottom-16" : ""}`}>{pinError}</p>}
        {!placing && !activeClashHighlight && matchedIndexEntry && (
          <div className="pointer-events-none absolute left-2 top-2 z-10 max-w-[calc(100%-7.5rem)] truncate rounded-md border border-bim-line bg-white/85 px-2 py-1 text-[11px] text-bim-ink2 shadow-sm backdrop-blur-md lg:hidden">
            <span className="font-mono font-bold text-bim-brandDark">#{matchedIndexEntry.revitElementId ?? matchedIndexEntry.expressId}</span>
            {` · ${matchedIndexEntry.name || matchedIndexEntry.ifcType}`}
          </div>
        )}
        {activeClashHighlight && (
          <div className={`pointer-events-none absolute ${legendBottom} left-3 z-30 inline-flex flex-wrap items-center gap-2.5 rounded-full border border-bim-lineStrong bg-white/90 px-3 py-1 text-[11px] font-bold text-bim-ink shadow-sm backdrop-blur-md`}>
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-full bg-[#DC2626]" />
              <span>Side A</span>
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-full bg-[#16A34A]" />
              <span>Side B</span>
            </span>
            <span className="text-slate-300">|</span>
            <span className="font-mono text-slate-800">
              {activeClashHighlight.row.gridLocation || "—"} : {activeClashHighlight.row.level || "—"}
            </span>
          </div>
        )}
        {showPushpins && !activeClashHighlight && pinnedIssues.map((iss) => {
          const isSel = iss.id === selectedIssue?.id;
          const color = pinSettings.statusColors[iss.status] ?? "#0369A1";
          const label = formatPushpinLabel(iss.displayId, pinSettings.labelFormat);
          const isDimmed = pinSettings.dimUnselected && Boolean(selectedIssue) && !isSel;
          return (
            <RichTooltip layout="contents" key={iss.id} title={`${iss.displayId} · ${iss.title}`}
              description={isTH ? "เลือกประเด็นที่ตรงกับหมุดนี้บนโมเดล" : "Select the issue associated with this model pin."} hint={isTH ? "รายละเอียดประเด็นจะเปิดในแผงด้านข้าง" : "The issue details open in the side panel."}>
              <button
                ref={(el) => {
                  if (el) pinElsRef.current.set(iss.id, el);
                  else pinElsRef.current.delete(iss.id);
                }}
                type="button"
                onClick={(ev) => {
                  ev.stopPropagation();
                  onSelectIssue(iss.id);
                }}
                aria-label={`${iss.displayId} · ${iss.title}`}
                style={{
                  left: 0,
                  top: 0,
                  display: "none",
                  pointerEvents: placing ? "none" : undefined,
                }}
                className={`absolute cursor-pointer transition-opacity duration-150 focus:outline-none ${
                  isSel ? "z-20" : isDimmed ? "z-10 opacity-60 hover:opacity-100" : "z-10"
                }`}
              >
                <PushpinMarkerSvg
                  shape={pinSettings.shape}
                  color={color}
                  label={label}
                  size={pinSettings.size}
                  selected={isSel}
                  showCrosshair={pinSettings.showCrosshairReticle}
                  basePx={42}
                />
              </button>
            </RichTooltip>
          );
        })}
        {draftPinPoint && (
          <div
            ref={draftPinElRef}
            style={{ left: 0, top: 0, display: "none" }}
            className="pointer-events-none absolute z-20 inline-flex items-center gap-1 rounded-full border-2 border-white bg-[#0369A1] px-2 py-0.5 text-[10px] font-bold text-white shadow-lg ring-2 ring-[#0369A1]/40"
          >
            <MapPin className="h-3 w-3 shrink-0" />
            <span>NEW</span>
          </div>
        )}

        {(spotAnnotations.length > 0 || spotToolActive) && (
          <SpotAnnotationsOverlay
            lang={lang}
            annotations={spotAnnotations}
            unit={spotUnit}
            notation={spotNotation}
            activeTool={measureTool}
            storeys={ifcStoreys}
            spotElsRef={spotElsRef}
            liveSpotElRef={liveSpotElRef}
            liveSpotMainElRef={liveSpotMainElRef}
            liveSpotSubElRef={liveSpotSubElRef}
            onRemove={(id) => {
              setSpotAnnotations((prev) => prev.filter((item) => item.id !== id));
            }}
          />
        )}

        {sectionBoxOn && showSectionHandles &&
          SECTION_BOX_FACES.map((face) => {
            const isHot = (draggingSectionFace ?? hoveredSectionFace) === face;
            const faceShort =
              face === "top"
                ? "+Z"
                : face === "bottom"
                ? "−Z"
                : face === "right"
                ? "+X"
                : face === "left"
                ? "−X"
                : face === "front"
                ? "−Y"
                : "+Y";
            const faceAria =
              face === "top"
                ? isTH
                  ? "ขยายหรือลากด้านบน (+Z)"
                  : "Adjust Top (+Z) face"
                : face === "bottom"
                ? isTH
                  ? "ขยายหรือลากด้านล่าง (−Z)"
                  : "Adjust Bottom (−Z) face"
                : face === "right"
                ? isTH
                  ? "ขยายหรือลากด้านขวา (+X)"
                  : "Adjust Right (+X) face"
                : face === "left"
                ? isTH
                  ? "ขยายหรือลากด้านซ้าย (−X)"
                  : "Adjust Left (−X) face"
                : face === "front"
                ? isTH
                  ? "ขยายหรือลากด้านหน้า (−Y)"
                  : "Adjust Front (−Y) face"
                : isTH
                ? "ขยายหรือลากด้านหลัง (+Y)"
                : "Adjust Back (+Y) face";

            return (
              <RichTooltip layout="contents" key={face} title={faceAria}
                description={isTH ? "ปรับตำแหน่งด้านนี้ของกล่องตัด" : "Move this side of the section box."} hint={
                  isTH
                    ? `${faceAria} · คลิก: ขยาย +${sectionBoxStep}m · Shift+คลิก: หด −${sectionBoxStep}m · หรือลากดึงหน้ากล่อง`
                    : `${faceAria} · Click: Expand +${sectionBoxStep}m · Shift+Click: Shrink −${sectionBoxStep}m · Or drag`
                }>
                <button
                  ref={(el) => {
                    if (el) sectionHandleElsRef.current.set(face, el);
                    else sectionHandleElsRef.current.delete(face);
                  }}
                  type="button"
                  aria-label={faceAria}
                  style={{ left: 0, top: 0, display: "none" }}
                  onClick={(ev) => ev.stopPropagation()}
                  onMouseEnter={() => {
                    hoveredSectionFaceRef.current = face;
                    setHoveredSectionFace(face);
                  }}
                  onMouseLeave={() => {
                    if (draggingSectionFaceRef.current !== face) {
                      hoveredSectionFaceRef.current = null;
                      setHoveredSectionFace(null);
                    }
                  }}
                  onPointerDown={(ev) => {
                    ev.stopPropagation();
                    ev.preventDefault();
                    try {
                      ev.currentTarget.setPointerCapture(ev.pointerId);
                    } catch {
                      // ignore if pointer capture is unsupported
                    }
                    if (controlsRef.current) {
                      controlsRef.current.enabled = false;
                    }
                    const proj = sectionHandleProjRef.current.get(face) ?? {
                      snx: 0,
                      sny: -1,
                      pixelsPerMeter: 0,
                    };
                    activeFaceDragRef.current = {
                      face,
                      startX: ev.clientX,
                      startY: ev.clientY,
                      snx: proj.snx,
                      sny: proj.sny,
                      pixelsPerMeter: proj.pixelsPerMeter,
                      startOffsets: { ...sectionBoxOffsetsRef.current },
                      moved: false,
                      shiftKey: ev.shiftKey,
                    };
                    draggingSectionFaceRef.current = face;
                    setDraggingSectionFace(face);
                  }}
                  onPointerMove={(ev) => {
                    const drag = activeFaceDragRef.current;
                    if (!drag || drag.face !== face) return;
                    ev.stopPropagation();
                    const dx = ev.clientX - drag.startX;
                    const dy = ev.clientY - drag.startY;
                    if (!drag.moved && Math.hypot(dx, dy) > 4) {
                      drag.moved = true;
                    }
                    if (
                      !drag.moved ||
                      !Number.isFinite(drag.pixelsPerMeter) ||
                      drag.pixelsPerMeter < SECTION_BOX_MIN_DRAG_PIXELS_PER_METER
                    ) {
                      return;
                    }
                    const base = sectionBaseBoxRef.current;
                    if (!base) return;
                    const projPx = dx * drag.snx + dy * drag.sny;
                    const deltaMeters = Math.round((projPx / drag.pixelsPerMeter) * 10) / 10;
                    const next = stepSectionBoxFace(base, drag.startOffsets, face, deltaMeters, sectionBoxModeRef.current === "pose" ? 0 : undefined);
                    sectionBoxOffsetsRef.current = next;
                    syncLiveSectionBoxPlanes(base, next, face);
                    projectSectionHandlesToScreen();
                    setSectionBoxOffsets(next);
                  }}
                  onPointerUp={(ev) => {
                    const drag = activeFaceDragRef.current;
                    if (!drag || drag.face !== face) return;
                    ev.stopPropagation();
                    try {
                      ev.currentTarget.releasePointerCapture(ev.pointerId);
                    } catch {
                      // ignore
                    }
                    if (controlsRef.current) {
                      controlsRef.current.enabled = true;
                    }
                    const wasClick = !drag.moved;
                    const shiftKey = drag.shiftKey;
                    activeFaceDragRef.current = null;
                    draggingSectionFaceRef.current = null;
                    setDraggingSectionFace(null);
                    if (wasClick) {
                      handleStepSectionBoxFace(face, shiftKey ? -sectionBoxStep : sectionBoxStep);
                    }
                  }}
                  onPointerCancel={(ev) => {
                    const drag = activeFaceDragRef.current;
                    if (!drag || drag.face !== face) return;
                    try {
                      ev.currentTarget.releasePointerCapture(ev.pointerId);
                    } catch {
                      // ignore
                    }
                    if (controlsRef.current) {
                      controlsRef.current.enabled = true;
                    }
                    activeFaceDragRef.current = null;
                    draggingSectionFaceRef.current = null;
                    setDraggingSectionFace(null);
                  }}
                  className={`group absolute z-10 inline-flex h-6 cursor-grab items-center gap-1 rounded-full border px-1.5 text-[9.5px] font-bold shadow-md backdrop-blur-sm transition-colors duration-150 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 active:cursor-grabbing ${
                    isHot
                      ? "border-white bg-bim-brand text-white"
                      : "border-bim-brand bg-white/95 text-bim-brandDark hover:bg-bim-brand hover:text-white"
                  }`}
                >
                  <span
                    data-handle-arrow
                    aria-hidden="true"
                    className="inline-flex h-3 w-3 shrink-0 items-center justify-center"
                  >
                    <ArrowRight size={12} strokeWidth={2} aria-hidden />
                  </span>
                  <span className="font-mono leading-none">{faceShort}</span>
                </button>
              </RichTooltip>
            );
          })}

        {sectionBoxOn && sectionBaseBox && (
          <SectionBoxHud
            lang={lang}
            baseBox={sectionBaseBox}
            offsets={sectionBoxOffsets}
            step={sectionBoxStep}
            onChangeStep={setSectionBoxStep}
            onStepFace={handleStepSectionBoxFace}
            onStepAll={handleStepAllSectionBoxFaces}
            onReset={resetSectionBoxOffsetsState}
            show3dHandles={showSectionHandles}
            onToggle3dHandles={() => setShowSectionHandles((v) => !v)}
            hoveredFace={draggingSectionFace ?? hoveredSectionFace}
            onHoverFace={(face) => {
              hoveredSectionFaceRef.current = face;
              setHoveredSectionFace(face);
            }}
            collapsed={sectionHudCollapsed}
            onToggleCollapsed={() => setSectionHudCollapsed((v) => !v)}
          />
        )}

        {(measureDistM != null || loadingMsg || spotToolActive || spotAnnotations.length > 0) && (
          <div className="pointer-events-none absolute left-3 top-3 z-20 flex max-w-[calc(100%-76px)] flex-wrap items-center gap-2">
            {measureDistM != null && (
              <div className="inline-flex items-center gap-1.5 rounded-full border border-bim-warn/40 bg-white/85 px-3 py-1 text-xs font-bold text-bim-warn shadow backdrop-blur-md">
                <Ruler className="h-3.5 w-3.5 shrink-0" strokeWidth={2} />
                <span className="font-mono tabular-nums">{measureDistM} m</span>
              </div>
            )}
            {(spotToolActive || spotAnnotations.length > 0) && (
              <div className="pointer-events-auto inline-flex flex-wrap items-center gap-1.5 rounded-full border border-bim-lineStrong bg-white/90 px-2.5 py-1 text-[11px] font-bold text-bim-ink shadow backdrop-blur-md">
                <span className={measureTool === "coordinate" ? "text-bim-brand" : "text-bim-warn"}>
                  {measureTool === "coordinate" ? (
                    <SpotCoordinateIcon className="h-3.5 w-3.5 shrink-0" />
                  ) : (
                    <SpotElevationIcon className="h-3.5 w-3.5 shrink-0" />
                  )}
                </span>
                <span>
                  {measureTool === "elevation"
                    ? isTH
                      ? "Spot Elevation: คลิกเพื่อปักระดับ"
                      : "Spot Elevation: Click to pin"
                    : measureTool === "coordinate"
                      ? isTH
                        ? "Spot Coordinate: คลิกเพื่อปักพิกัด"
                        : "Spot Coordinate: Click to pin"
                      : isTH
                        ? "ป้าย Spot 3D"
                        : "Spot Tags"}
                </span>
                <span className="rounded-full border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[10px] tabular-nums text-bim-ink2">
                  {spotAnnotations.length}
                </span>
                <RichTooltip
                  layout="contents"
                  title={isTH ? "สลับหน่วย m / mm" : "Toggle Unit m / mm"}
                  description={isTH ? "สลับหน่วยแสดงผลระหว่างเมตร (m) และมิลลิเมตร (mm)" : "Switch unit between meters (m) and millimeters (mm)."}
                >
                  <button
                    type="button"
                    onClick={() => setSpotUnit((u) => (u === "m" ? "mm" : "m"))}
                    className="h-5 cursor-pointer rounded-full border border-bim-lineStrong bg-bim-surface px-2 font-mono text-[10px] font-bold text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    {spotUnit === "m" ? "m → mm" : "mm → m"}
                  </button>
                </RichTooltip>
                {(measureTool === "coordinate" || spotAnnotations.some((s) => s.kind === "coordinate")) && (
                  <RichTooltip
                    layout="contents"
                    title={isTH ? "สลับรูปแบบพิกัด" : "Toggle Coordinate Format"}
                    description={isTH ? "สลับการแสดงผลระหว่าง N/E/EL และ X/Y/Z" : "Switch between N/E/EL and X/Y/Z coordinate labels."}
                  >
                    <button
                      type="button"
                      onClick={() => setSpotNotation((n) => (n === "NE" ? "XYZ" : "NE"))}
                      className="h-5 cursor-pointer rounded-full border border-bim-lineStrong bg-bim-surface px-2 font-mono text-[10px] font-bold text-bim-ink2 transition-colors hover:border-bim-brand hover:bg-bim-brandSoft hover:text-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    >
                      {spotNotation === "NE" ? "N/E/EL" : "X/Y/Z"}
                    </button>
                  </RichTooltip>
                )}
                {spotAnnotations.length > 0 && (
                  <RichTooltip
                    layout="contents"
                    title={isTH ? "ล้างป้ายทั้งหมด" : "Clear All Tags"}
                    description={isTH ? "ลบป้าย Spot Elevation / Coordinate ทั้งหมดออกจากหน้าจอ 3D" : "Remove all pinned spot annotations from the 3D view."}
                  >
                    <button
                      type="button"
                      onClick={() => setSpotAnnotations([])}
                      className="h-5 cursor-pointer rounded-full border border-bim-lineStrong bg-bim-surface px-2 text-[10px] font-bold text-bim-danger transition-colors hover:border-bim-danger hover:bg-bim-dangerSoft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    >
                      {isTH ? "ล้างทั้งหมด" : "Clear"}
                    </button>
                  </RichTooltip>
                )}
                {spotToolActive && (
                  <RichTooltip
                    layout="contents"
                    title={isTH ? "ออกจากโหมด Spot" : "Exit Spot Mode"}
                    description={isTH ? "ปิดตัวชี้วัดและกลับสู่โหมดดูโมเดลปกติ (Esc)" : "Exit Spot tool mode and return to normal cursor (Esc)."}
                  >
                    <button
                      type="button"
                      onClick={() => {
                        setMeasureTool("off");
                        hideLiveSpotOverlay();
                      }}
                      aria-label={isTH ? "ปิดโหมด Spot" : "Exit Spot Mode"}
                      className="inline-flex h-5 w-5 cursor-pointer items-center justify-center rounded-full border border-bim-lineStrong bg-bim-surface text-bim-ink2 transition-colors hover:border-bim-danger hover:bg-bim-dangerSoft hover:text-bim-danger focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                    >
                      <X className="h-3 w-3" strokeWidth={2.2} />
                    </button>
                  </RichTooltip>
                )}
              </div>
            )}
            {loadingMsg && (
              <div
                role="status"
                aria-live="polite"
                className="inline-flex max-w-full items-center gap-2 rounded-full border border-bim-brand/30 bg-white/90 px-3 py-1 text-xs font-semibold text-bim-brandDark shadow-md backdrop-blur-md"
              >
                <Loader2 className="h-3.5 w-3.5 shrink-0 text-bim-brand motion-safe:animate-spin" strokeWidth={2.2} aria-hidden />
                <span className="truncate">{loadingMsg}</span>
              </div>
            )}
          </div>
        )}

        {!activeClashHighlight && highlightClashOn && (selectedIssue?.elementRefs?.length ?? 0) > 0 && (
          <div className={`pointer-events-none absolute ${legendBottom} left-3 z-20 inline-flex items-center gap-3 rounded-full border border-bim-lineStrong bg-white/85 px-3 py-1 text-[10.5px] font-bold text-bim-ink shadow-sm backdrop-blur-md`}>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2 w-2 rounded-full bg-[#DC2626]" />
              <span>Side A</span>
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2 w-2 rounded-full bg-[#16A34A]" />
              <span>Side B</span>
            </span>
          </div>
        )}

        <ViewCubeOverlay
          lang={lang}
          cubeTransformRef={viewCubeTransformRef}
          onSelectDirection={(dir) => animateToDirection(dir)}
          onDragOrbit={handleViewCubeDragOrbit}
          onResetHome={() => {
            cameraAnimRef.current = null;
            handleZoomExtents();
          }}
        />

        {!hasRealIfcModels && !loadingMsg && (
          <div className="pointer-events-none absolute inset-0 z-10 flex items-center justify-center p-4">
            <div className="pointer-events-auto flex max-w-sm flex-col items-center rounded-xl border border-bim-lineStrong bg-white/90 px-6 py-5 text-center shadow-sm backdrop-blur-md">
              <div className="mb-2 flex h-10 w-10 items-center justify-center rounded-lg bg-bim-brandSoft text-bim-brandDark">
                <Box className="h-5 w-5" strokeWidth={1.9} />
              </div>
              <div className="text-sm font-bold text-bim-ink">
                {isTH ? "ยังไม่มีโมเดล 3D (.ifc)" : "No 3D (.ifc) Model Loaded"}
              </div>
              <p className="mt-1 text-[11.5px] leading-relaxed text-bim-ink2">
                {isTH
                  ? "อัปโหลดไฟล์ .ifc ของอาคารนี้เพื่อดูโครงสร้าง 3D และจับคู่กับหมุด BIM Issues"
                  : "Upload an .ifc model for this building to inspect 3D geometry alongside BIM Issue pins."}
              </p>
              {allowManageModels && (
                <RichTooltip layout="contents" title={isTH ? "เพิ่มโมเดล 3D" : "Add 3D model"}
                  description={isTH ? "เลือกไฟล์โมเดลที่จะเปิดในอาคารนี้" : "Choose a model file to open in this building."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    onClick={() =>
                      setModelModalState({ open: true, mode: "add", targetId: null })
                    }
                    className="mt-3 inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-md bg-bim-brand px-4 text-xs font-semibold text-white transition-colors hover:bg-bim-brandDark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40"
                  >
                    <Upload className="h-3.5 w-3.5" strokeWidth={2} />
                    <span>{isTH ? "+ เพิ่มโมเดล .ifc" : "+ Add .ifc Model"}</span>
                  </button>
                </RichTooltip>
              )}
            </div>
          </div>
        )}

        {contextMenu && (
          <div
            ref={contextMenuElRef}
            role="menu"
            aria-label={isTH ? "เมนูคำสั่ง Navisworks 3D" : "Navisworks 3D Context Menu"}
            onContextMenu={(ev) => ev.preventDefault()}
            onPointerDown={(ev) => ev.stopPropagation()}
            style={{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }}
            className="absolute z-30 w-[236px] overflow-hidden rounded-lg border border-bim-lineStrong bg-bim-surface py-1 text-[11.5px] text-bim-ink shadow-lg"
          >
            <div className="truncate border-b border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[10.5px] font-bold text-bim-ink2">
              <Box size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
              {contextMenu.targetLabel
                ? contextMenu.targetLabel
                : isTH ? "มุมมอง 3D (Navisworks)" : "3D Viewport (Navisworks)"}
            </div>

            <RichTooltip layout="contents" title={isTH ? "โฟกัสชิ้นงานที่เลือก" : "Focus selected element"}
              description={isTH ? "เลื่อนกล้อง 3D ไปยังชิ้นงานที่เลือก" : "Move the 3D camera to the selected element."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                role="menuitem"
                disabled={!contextMenu.focusPoint && !contextMenu.targetElementKey}
                onClick={() => {
                  handleFocusElement(contextMenu.targetElementKey, contextMenu.focusPoint);
                  setContextMenu(null);
                }}
                className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark disabled:cursor-not-allowed disabled:text-bim-ink3 disabled:hover:bg-transparent"
              >
                <span className="inline-flex items-center gap-1.5"><Crosshair size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ซูมไปที่ชิ้นงานที่เลือก" : "Focus on Selected"}</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "ซ่อนชิ้นงานที่เลือก" : "Hide selected element"}
              description={isTH ? "ซ่อนชิ้นงานที่เลือกชั่วคราว" : "Temporarily hide the selected element."}
              hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
              <button
                type="button"
                role="menuitem"
                disabled={!contextMenu.targetElementKey}
                onClick={() => handleHideElement(contextMenu.targetElementKey)}
                className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark disabled:cursor-not-allowed disabled:text-bim-ink3 disabled:hover:bg-transparent"
              >
                <span className="inline-flex items-center gap-1.5"><EyeOff size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ซ่อนชิ้นงานนี้" : "Hide Selected Element"}</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "ไฮไลต์คู่ชน" : "Clash highlight"}
              description={isTH ? "สลับการเน้นชิ้นงานทั้งสองฝั่งของคู่ชน" : "Toggle the highlights on the two sides of the clash."}
              hint={isTH ? "คีย์ลัด H" : "Shortcut: H."}>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  setHighlightClashOn((v) => !v);
                  setContextMenu(null);
                }}
                className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                  highlightClashOn ? "bg-bim-brandSoft/60 text-bim-brandDark" : ""
                }`}
              >
                <span className="inline-flex items-center gap-1.5"><Layers size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ไฮไลต์ Side A / B" : "Clash Highlight (Side A/B)"}</span>
                <span className="font-mono text-[10px] text-bim-ink3">H</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "แยกชิ้นงาน" : "Isolate"}
              description={isTH ? "สลับระหว่างมุมมองแยกชิ้นงานกับมุมมองปกติ" : "Switch between isolated and normal view."}
              hint={isTH ? "คีย์ลัด I" : "Shortcut: I."}>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  setIsolateMode((m) => (m === "off" ? "dim" : "off"));
                  setContextMenu(null);
                }}
                className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                  isolateOn ? "bg-bim-brandSoft/60 text-bim-brandDark" : ""
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <Crosshair size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {isolateOn
                    ? isTH
                      ? "ยกเลิก Isolate"
                      : "Exit Isolate"
                    : isTH
                    ? "Isolate / ซ่อนชิ้นอื่น"
                    : "Isolate / Hide Unselected"}
                </span>
                <span className="font-mono text-[10px] text-bim-ink3">I</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "กล่องตัด" : "Section Box"}
              description={isTH ? "สลับกล่องตัดรอบประเด็น" : "Toggle the section box around the issue."}
              hint={isTH ? "คีย์ลัด B" : "Shortcut: B."}>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  if (sectionBoxOn) {
                    activateSectionBox("off");
                  } else {
                    const pt =
                      contextMenu.targetElementKey && contextMenu.focusPoint
                        ? {
                            x: contextMenu.focusPoint.x,
                            y: contextMenu.focusPoint.y,
                            z: contextMenu.focusPoint.z,
                          }
                        : null;
                    activateSectionBox("3m", { preferPoint: pt });
                  }
                  setContextMenu(null);
                }}
                className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                  sectionBoxOn ? "bg-bim-brandSoft/60 text-bim-brandDark" : ""
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <Scissors size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {sectionBoxOn
                    ? isTH
                      ? "ปิด Section Box"
                      : "Disable Section Box"
                    : isTH
                    ? "ตัด Section Box ±3m"
                    : "Section Box ±3m"}
                </span>
                <span className="font-mono text-[10px] text-bim-ink3">B</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "วัดระยะ" : "Measure"}
              description={isTH ? "สลับเครื่องมือวัดระยะระหว่างสองจุด" : "Toggle the point-to-point measuring tool."}
              hint={isTH ? "คีย์ลัด M" : "Shortcut: M."}>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  lastMeasureToolRef.current = "distance";
                  setMeasureTool((prev) => {
                    if (prev === "distance") {
                      clearAndDisposeGroup(measureGroupRef.current, getSharedSceneMaterials());
                      setMeasurePts([]);
                      setMeasureDistM(null);
                      return "off";
                    }
                    hideLiveSpotOverlay();
                    return "distance";
                  });
                  setContextMenu(null);
                }}
                className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                  measureOn ? "bg-bim-warnSoft text-bim-warn" : ""
                }`}
              >
                <span className="inline-flex items-center gap-1.5">
                  <Ruler size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden />{" "}
                  {measureOn
                    ? isTH
                      ? "ปิดเครื่องมือวัดระยะ"
                      : "Exit Measure"
                    : isTH
                    ? "วัดระยะ 2 จุด"
                    : "Measure 2 Points"}
                </span>
                <span className="font-mono text-[10px] text-bim-ink3">M</span>
              </button>
            </RichTooltip>

            <div className="my-1 border-t border-bim-line" />

            <RichTooltip layout="contents" title={isTH ? "ซูมเต็มโมเดล" : "Zoom all"}
              description={isTH ? "จัดโมเดลให้พอดีกับมุมมองปัจจุบัน" : "Fit the model into the current viewport."}
              hint={isTH ? "คีย์ลัด Home" : "Shortcut: Home."}>
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  handleZoomExtents();
                  setContextMenu(null);
                }}
                className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark"
              >
                <span className="inline-flex items-center gap-1.5"><Maximize2 size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "ซูมเต็มโมเดล" : "Zoom All"}</span>
                <span className="font-mono text-[10px] text-bim-ink3">Home</span>
              </button>
            </RichTooltip>

            <RichTooltip layout="contents" title={isTH ? "แสดงชิ้นงานที่ซ่อน" : "Show hidden elements"}
              description={isTH ? "แสดงชิ้นงานที่ซ่อนไว้ในมุมมองนี้" : "Restore elements hidden in this view."}
              hint={isTH ? "คีย์ลัด Esc" : "Shortcut: Esc."}>
              <button
                type="button"
                role="menuitem"
                onClick={handleResetView}
                className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark"
              >
                <span>
                  ↺ {isTH ? "แสดงทั้งหมด / รีเซ็ตมุมมอง" : "Unhide All / Reset View"}
                  {hiddenElementKeys.length > 0 ? ` (${hiddenElementKeys.length})` : ""}
                </span>
                <span className="font-mono text-[10px] text-bim-ink3">Esc</span>
              </button>
            </RichTooltip>

            {!isReadOnly && (canCaptureAfter ?? true) && selectedIssue && (
              <>
                <div className="my-1 border-t border-bim-line" />
                <RichTooltip layout="contents" title={isTH ? "บันทึกภาพ After" : "Capture After image"}
                  description={isTH ? "บันทึกภาพมุมมอง 3D ปัจจุบันสำหรับประเด็นนี้" : "Capture the current 3D view for the issue."}
                  hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
                  <button
                    type="button"
                    role="menuitem"
                    onClick={() => {
                      setContextMenu(null);
                      handleCaptureSnapshot();
                    }}
                    className="flex w-full items-center justify-between px-3 py-1.5 text-left font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                  >
                    <span className="inline-flex items-center gap-1.5"><Camera size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> {isTH ? "แคปเป็นภาพ After" : "Capture as After Photo"}</span>
                  </button>
                </RichTooltip>
              </>
            )}
          </div>
        )}
      </div>

      {/* Bottom Element Lookup & Coordinate Readout */}
      <div className="hidden shrink-0 flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[11px] text-bim-ink2 lg:flex">
        <div>
          {activeClashHighlight ? (
            <span className="font-mono">
              <b>{activeClashHighlight.row.name}</b>
              {activeClashHighlight.row.sides[0]?.elementId ? ` · A #${activeClashHighlight.row.sides[0].elementId}` : ""}
              {activeClashHighlight.row.sides[1]?.elementId ? ` vs B #${activeClashHighlight.row.sides[1].elementId}` : ""}
              {activeClashHighlight.row.penetrationMeters != null
                ? ` · ${(activeClashHighlight.row.penetrationMeters * 1000).toFixed(1)} mm`
                : ""}
            </span>
          ) : matchedIndexEntry ? (
            <>
              <Box size={14} strokeWidth={1.85} className="inline-block shrink-0 align-[-0.125em]" aria-hidden /> <b>{matchedIndexEntry.ifcType}</b> · Revit <code>#{matchedIndexEntry.revitElementId ?? matchedIndexEntry.expressId}</code>
              {matchedIndexEntry.name ? ` · ${matchedIndexEntry.name}` : ""}
            </>
          ) : (
            <span>
              {isTH ? "คลิกชิ้นงานบน 3D หรือหมุด Issue เพื่อตรวจสอบ Element" : "Click any 3D mesh or Issue pin to inspect"}
            </span>
          )}
        </div>
        <div className="flex flex-wrap items-center gap-2 font-mono text-[10.5px]">
          {(activeClashHighlight?.row.pointMeters || selectedIssue?.pinMetersX != null) && (
            <>
              <span className="tabular-nums">
                {activeClashHighlight?.row.pointMeters
                  ? `Clash Z-Up (${activeClashHighlight.row.pointMeters.x.toFixed(2)}, ${activeClashHighlight.row.pointMeters.y.toFixed(2)}, ${activeClashHighlight.row.pointMeters.z.toFixed(2)}m)`
                  : `BIM Z-Up (${selectedIssue!.pinMetersX!.toFixed(2)}, ${(selectedIssue!.pinMetersY ?? 0).toFixed(2)}, ${(selectedIssue!.pinMetersZ ?? 0).toFixed(2)}m)`}
              </span>
              <span className="h-4 w-px shrink-0 bg-bim-lineStrong" aria-hidden />
            </>
          )}
          <ViewportNavHints lang={lang} />
        </div>
      </div>

      <IfcModelUploadModal
        lang={lang}
        isOpen={modelModalState.open}
        initialMode={modelModalState.mode}
        initialTargetId={modelModalState.targetId}
        models={federatedModels}
        cloudSyncEnabled={Boolean(onPublishModelToCloud)}
        onClose={() => setModelModalState((s) => ({ ...s, open: false }))}
        onSubmit={handleModalModelSubmit}
      />
      {pinSettingsModalOpen && (
        <PushpinSettingsModal
          lang={lang}
          onClose={() => setPinSettingsModalOpen(false)}
          onSaved={(next) => {
            setPinSettings(next);
            setShowPushpins(next.defaultShowPushpins);
            setPinSettingsModalOpen(false);
          }}
        />
      )}
    </section>
  );
}
