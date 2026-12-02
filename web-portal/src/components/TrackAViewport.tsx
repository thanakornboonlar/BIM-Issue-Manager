"use client";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
import JSZip from "jszip";
import { bimMetersToThree, DEFAULT_ORIGIN_OFFSET, threeToBimMeters } from "@/lib/coord-3d";
import { clearOldFragVersions, computeSha256Hex, getCachedFrag, putCachedFrag } from "@/lib/frag-cache";
import {
  computePlanCalibrationFromBounds,
  DEFAULT_DEMO_GRID_AXES,
  DEFAULT_DEMO_STOREYS,
  extractIfcGridsAndStoreys,
} from "@/lib/ifc-grid-plan";
import {
  normalizeDir,
  shortestAngleDelta,
  threeMatrixInverseToCss3d,
  type Vec3,
} from "@/lib/viewcube-math";
import { ViewCubeOverlay } from "./ViewCubeOverlay";
import type {
  BimIssueModel,
  FederatedModelEntry,
  GeneratedFloorPlanPayload,
  IfcElementIndexEntry,
  IfcGridAxisLine,
  IfcStoreyInfo,
  OriginOffset,
  RoomModel,
} from "@/lib/types";

interface TrackAViewportProps {
  lang: "th" | "en";
  isReadOnly: boolean;
  issues: BimIssueModel[];
  selectedIssue: BimIssueModel | null;
  selectedRoom: RoomModel | null;
  activeRoomCutId: string | null;
  originOffset: OriginOffset;
  federatedModels: FederatedModelEntry[];
  ifcGridAxes?: IfcGridAxisLine[];
  ifcStoreys?: IfcStoreyInfo[];
  onChangeOriginOffset: (next: OriginOffset) => void;
  onRegisterModel: (model: FederatedModelEntry, indexEntries: IfcElementIndexEntry[]) => void;
  onToggleModelVisible: (modelId: string) => void;
  onSelectIssue: (issueId: string) => void;
  onCaptureAfter: (dataUrl: string) => void;
  onUpdateElementIndex?: (entries: IfcElementIndexEntry[]) => void;
  onIfcMetadataExtracted?: (meta: { gridAxes: IfcGridAxisLine[]; storeys: IfcStoreyInfo[] }) => void;
  onGenerate2dPlanFrom3d?: (plan: GeneratedFloorPlanPayload) => void;
}

interface ScreenPin {
  issue: BimIssueModel;
  x: number;
  y: number;
  visible: boolean;
}

interface ViewportContextMenu {
  x: number;
  y: number;
  targetLabel: string | null;
  targetElementKey: string | null;
  focusPoint: THREE.Vector3 | null;
}

function makeElementKey(modelId?: string, expressId?: number): string | null {
  if (expressId == null) return null;
  return `${modelId || "demo-federated"}:${expressId}`;
}

const PIN_COLOR_HEX: Record<string, string> = {
  Open: "#B42318",
  InProgress: "#0F6CBD",
  Pending: "#B45309",
  InReview: "#9A6700",
  Closed: "#15803D",
};

function inferDiscipline(ifcTypeName: string): string {
  const t = ifcTypeName.toUpperCase();
  if (/BEAM|COLUMN|FOOTING|PILE|SLAB|STRUCTURAL/.test(t)) return "ST";
  if (/DUCT|AIRTERMINAL|DAMPER|FAN/.test(t)) return "HVAC";
  if (/FIRESUPPRESSION|SPRINKLER/.test(t)) return "FP";
  if (/PIPE|VALVE|PUMP|PLUMBING|SANITARY|FLOW/.test(t)) return "MEP";
  return "AR";
}

function buildDemoBimGroup(): { group: THREE.Group; indexEntries: IfcElementIndexEntry[] } {
  const root = new THREE.Group();
  root.name = "model-demo-federated";
  const indexEntries: IfcElementIndexEntry[] = [];

  const registerMesh = (
    mesh: THREE.Mesh,
    discipline: string,
    expressId: number,
    revitId: string,
    ifcType: string,
    name: string
  ) => {
    mesh.userData = {
      modelId: "demo-federated",
      discipline,
      expressId,
      revitElementId: revitId,
      ifcType,
      name,
      origMaterial: mesh.material,
    };
    root.add(mesh);
    indexEntries.push({
      expressId,
      revitElementId: revitId,
      globalId: `DEMO-${expressId}`,
      ifcType,
      name,
      discipline,
      modelId: "demo-federated",
    });
  };

  // AR Floor Slab + Partition Walls + Ceiling Grid (#10274674)
  const slab = new THREE.Mesh(
    new THREE.BoxGeometry(24, 0.3, 18),
    new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.85, metalness: 0.05 })
  );
  slab.position.set(12, -0.15, -9);
  registerMesh(slab, "AR", 1001, "1001001", "IfcSlab", "Level 02 Structural Slab");

  const wall1 = new THREE.Mesh(
    new THREE.BoxGeometry(0.25, 3.6, 12),
    new THREE.MeshStandardMaterial({ color: 0xcbd5e1, transparent: true, opacity: 0.72 })
  );
  wall1.position.set(4, 1.8, -8);
  registerMesh(wall1, "AR", 1002, "1001002", "IfcWall", "ICU Partition Wall");

  const ceilingGrid = new THREE.Mesh(
    new THREE.BoxGeometry(6.5, 0.08, 5.5),
    new THREE.MeshStandardMaterial({ color: 0x94a3b8, transparent: true, opacity: 0.65 })
  );
  ceilingGrid.position.set(8.5, 2.85, -7.2);
  registerMesh(ceilingGrid, "AR", 48192, "10274674", "IfcCovering", "Ceiling Grid Support Frame");

  // ST RC Beam B2B (#710422)
  const beam = new THREE.Mesh(
    new THREE.BoxGeometry(16, 0.65, 0.45),
    new THREE.MeshStandardMaterial({ color: 0x64748b, roughness: 0.7 })
  );
  beam.position.set(12, 3.25, -7.2);
  registerMesh(beam, "ST", 2001, "710422", "IfcBeam", "RC Beam B2B");

  // MEP Chilled Water Pipe (#884120)
  const pipe = new THREE.Mesh(
    new THREE.CylinderGeometry(0.14, 0.14, 14, 16),
    new THREE.MeshStandardMaterial({ color: 0x0f6cbd, metalness: 0.25, roughness: 0.45 })
  );
  pipe.rotation.z = Math.PI / 2;
  pipe.position.set(11, 2.98, -7.2);
  registerMesh(pipe, "MEP", 19402, "884120", "IfcPipeSegment", "CHW Supply Pipe 150mm");

  // HVAC Supply Duct (#551904)
  const duct = new THREE.Mesh(
    new THREE.BoxGeometry(12, 0.42, 0.7),
    new THREE.MeshStandardMaterial({ color: 0x0e7490, metalness: 0.3, roughness: 0.5 })
  );
  duct.position.set(12.5, 2.92, -10.5);
  registerMesh(duct, "HVAC", 3001, "551904", "IfcDuctSegment", "HEPA Supply Duct");

  // FP Sprinkler Branch (#653912)
  const fpPipe = new THREE.Mesh(
    new THREE.CylinderGeometry(0.06, 0.06, 10, 12),
    new THREE.MeshStandardMaterial({ color: 0xb42318, metalness: 0.2, roughness: 0.5 })
  );
  fpPipe.rotation.x = Math.PI / 2;
  fpPipe.position.set(15.2, 2.75, -8.8);
  registerMesh(fpPipe, "FP", 33210, "653912", "IfcFireSuppressionTerminal", "Sprinkler Branch Line");

  return { group: root, indexEntries };
}

export default function TrackAViewport({
  lang,
  isReadOnly,
  issues,
  selectedIssue,
  selectedRoom,
  activeRoomCutId,
  originOffset,
  federatedModels,
  ifcGridAxes = DEFAULT_DEMO_GRID_AXES,
  ifcStoreys = DEFAULT_DEMO_STOREYS,
  onChangeOriginOffset,
  onRegisterModel,
  onToggleModelVisible,
  onSelectIssue,
  onCaptureAfter,
  onIfcMetadataExtracted,
  onGenerate2dPlanFrom3d,
}: TrackAViewportProps) {
  const isTH = lang === "th";
  const mountRef = useRef<HTMLDivElement | null>(null);
  const rendererRef = useRef<THREE.WebGLRenderer | null>(null);
  const sceneRef = useRef<THREE.Scene | null>(null);
  const cameraRef = useRef<THREE.PerspectiveCamera | null>(null);
  const controlsRef = useRef<OrbitControls | null>(null);
  const modelsRootRef = useRef<THREE.Group | null>(null);
  const gridLinesGroupRef = useRef<THREE.Group | null>(null);
  const measureGroupRef = useRef<THREE.Group | null>(null);
  const sectionHelperRef = useRef<THREE.Box3Helper | null>(null);
  const clipPlanesRef = useRef<THREE.Plane[]>([]);
  const animRef = useRef<number>(0);

  const [activeDisciplines, setActiveDisciplines] = useState<Record<string, boolean>>({
    AR: true,
    ST: true,
    MEP: true,
    HVAC: true,
    FP: true,
  });
  const [sectionBoxOn, setSectionBoxOn] = useState(false);
  const [isolateOn, setIsolateOn] = useState(false);
  const [measureOn, setMeasureOn] = useState(false);
  const [measurePts, setMeasurePts] = useState<THREE.Vector3[]>([]);
  const [measureDistM, setMeasureDistM] = useState<number | null>(null);
  const [pickedElement, setPickedElement] = useState<IfcElementIndexEntry | null>(null);
  const [hiddenElementKeys, setHiddenElementKeys] = useState<string[]>([]);
  const [contextMenu, setContextMenu] = useState<ViewportContextMenu | null>(null);
  const [elementIndex, setElementIndex] = useState<IfcElementIndexEntry[]>([]);
  const [loadingMsg, setLoadingMsg] = useState("");
  const [screenPins, setScreenPins] = useState<ScreenPin[]>([]);
  const [showOriginCalib, setShowOriginCalib] = useState(false);
  const [show3dGrids, setShow3dGrids] = useState(true);
  const [cutPlanOpen, setCutPlanOpen] = useState(false);
  const [cutElevationM, setCutElevationM] = useState(0);
  const [cutOffsetM, setCutOffsetM] = useState(1.2);
  const [cutStoreyName, setCutStoreyName] = useState("");
  const [sceneReady, setSceneReady] = useState(false);
  const [sceneAnchorVersion, setSceneAnchorVersion] = useState(0);
  const [ifcError, setIfcError] = useState("");
  const restoredModelIdsRef = useRef<Set<string>>(new Set());
  const sceneAnchorRef = useRef<{ x: number; y: number; z: number }>({ x: 0, y: 0, z: 0 });

  const issuesRef = useRef(issues);
  issuesRef.current = issues;
  const originRef = useRef(originOffset);
  originRef.current = originOffset;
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

  const animateToDirection = useCallback((dir: Vec3) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;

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
  }, []);

  const handleViewCubeDragOrbit = useCallback((dx: number, dy: number) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;

    cameraAnimRef.current = null;
    const offset = cam.position.clone().sub(ctrl.target);
    const sph = new THREE.Spherical().setFromVector3(offset);
    sph.theta -= dx * 0.012;
    sph.phi = Math.max(0.06, Math.min(Math.PI - 0.06, sph.phi - dy * 0.012));
    offset.setFromSpherical(sph);
    cam.position.copy(ctrl.target).add(offset);
    ctrl.update();
  }, []);

  const selectHitObject = useCallback(
    (hit: THREE.Intersection): { element: IfcElementIndexEntry | null; center: THREE.Vector3 } => {
      const ud = hit.object.userData as {
        expressId?: number;
        revitElementId?: string;
        ifcType?: string;
        name?: string;
        discipline?: string;
        modelId?: string;
      };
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
          modelId: ud.modelId || "demo-federated",
        };
        setPickedElement(entry);
        return { element: entry, center };
      }

      return { element: pickedElementRef.current, center };
    },
    []
  );

  const handleResetView = useCallback(() => {
    if (measureGroupRef.current) measureGroupRef.current.clear();
    setMeasurePts([]);
    setMeasureDistM(null);
    setMeasureOn(false);
    setIsolateOn(false);
    setSectionBoxOn(false);
    setHiddenElementKeys([]);
    setPickedElement(null);
    selectedMeshCenterRef.current = null;
    setContextMenu(null);
  }, []);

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

  const raycastSurfaceAtClient = useCallback((clientX: number, clientY: number) => {
    const renderer = rendererRef.current;
    const cam = cameraRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!renderer || !cam || !modelsRoot) return null;

    const rect = renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(
      ((clientX - rect.left) / Math.max(1, rect.width)) * 2 - 1,
      -((clientY - rect.top) / Math.max(1, rect.height)) * 2 + 1
    );
    const ray = new THREE.Raycaster();
    ray.setFromCamera(ndc, cam);
    const hits = ray.intersectObjects(modelsRoot.children, true).filter((h) => h.object.visible);
    return hits.length > 0 ? hits[0] : null;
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
    },
    [computeRobustBounds]
  );

  const handleZoomExtents = useCallback(() => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!cam || !ctrl || !modelsRoot) return;
    frameCameraToRoot(modelsRoot, cam, ctrl);
  }, [frameCameraToRoot]);

  const projectPinsToScreen = useCallback(() => {
    const cam = cameraRef.current;
    const renderer = rendererRef.current;
    if (!cam || !renderer) return;
    const width = renderer.domElement.clientWidth;
    const height = renderer.domElement.clientHeight;
    if (width <= 0 || height <= 0) return;

    const list: ScreenPin[] = [];
    for (const iss of issuesRef.current) {
      if (iss.pinMetersX == null || iss.pinMetersY == null) continue;
      const p3 = toScenePoint(
        { x: iss.pinMetersX, y: iss.pinMetersY, z: iss.pinMetersZ ?? 2.8 },
        originRef.current
      );
      const vec = new THREE.Vector3(p3.x, p3.y, p3.z);
      vec.project(cam);
      const visible = vec.z >= -1 && vec.z <= 1;
      list.push({
        issue: iss,
        x: (vec.x * 0.5 + 0.5) * width,
        y: (-vec.y * 0.5 + 0.5) * height,
        visible,
      });
    }
    setScreenPins(list);
  }, [toScenePoint]);

  // Initialize Three.js WebGL2 Scene cleanly once
  useEffect(() => {
    const container = mountRef.current;
    if (!container) return;

    const scene = new THREE.Scene();
    scene.background = new THREE.Color(0xdce7f3);
    sceneRef.current = scene;

    const camera = new THREE.PerspectiveCamera(48, Math.max(1, container.clientWidth) / Math.max(1, container.clientHeight), 0.1, 2000);
    camera.position.set(24, 16, 12);
    cameraRef.current = camera;

    const renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.setSize(container.clientWidth, container.clientHeight);
    renderer.localClippingEnabled = true;
    rendererRef.current = renderer;
    container.appendChild(renderer.domElement);

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;
    controls.dampingFactor = 0.08;
    controls.screenSpacePanning = true;
    controls.zoomToCursor = true;
    controls.minPolarAngle = 0.05;
    controls.maxPolarAngle = Math.PI - 0.05;
    controls.mouseButtons = {
      LEFT: null,
      MIDDLE: THREE.MOUSE.PAN,
      RIGHT: THREE.MOUSE.PAN,
    };
    controls.target.set(11, 2.0, -8);
    controls.update();
    controlsRef.current = controls;

    const dom = renderer.domElement;

    const showPivotAt = (pt: THREE.Vector3) => {
      if (!pivotMarkerRef.current) return;
      pivotMarkerRef.current.position.copy(pt);
      pivotMarkerRef.current.visible = true;
    };

    const hidePivot = () => {
      if (pivotMarkerRef.current) {
        pivotMarkerRef.current.visible = false;
      }
    };

    const onPointerDownCapture = (e: PointerEvent) => {
      setContextMenu(null);
      if (cameraAnimRef.current) {
        cameraAnimRef.current = null;
        controls.enableDamping = true;
      }

      if (e.button === 0) {
        leftDownPosRef.current = { x: e.clientX, y: e.clientY };
        return;
      }

      if (e.button === 1) {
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

        // OrbitControls natively flips MIDDLE (MOUSE.PAN) -> ROTATE when shiftKey is held!
        // Never mutate controls.mouseButtons.MIDDLE to ROTATE on shiftKey, or OrbitControls double-flips back to PAN.
        if (e.shiftKey) {
          if (selectedMeshCenterRef.current) {
            controls.target.copy(selectedMeshCenterRef.current);
            showPivotAt(selectedMeshCenterRef.current);
          } else {
            const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
            if (hit) {
              controls.target.copy(hit.point);
              showPivotAt(hit.point);
            } else {
              showPivotAt(controls.target);
            }
          }
        }
        return;
      }

      if (e.button === 2) {
        rightDownPosRef.current = { x: e.clientX, y: e.clientY };
        // OrbitControls natively flips RIGHT (MOUSE.PAN) -> ROTATE when shiftKey is held.
        if (e.shiftKey) {
          if (selectedMeshCenterRef.current) {
            controls.target.copy(selectedMeshCenterRef.current);
            showPivotAt(selectedMeshCenterRef.current);
          } else {
            const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
            if (hit) {
              controls.target.copy(hit.point);
              showPivotAt(hit.point);
            } else {
              showPivotAt(controls.target);
            }
          }
        }
      }
    };

    const onMouseDownBlockMiddle = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    const onAuxClick = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    const onWheelCloseMenu = () => {
      setContextMenu(null);
      if (cameraAnimRef.current) {
        cameraAnimRef.current = null;
        controls.enableDamping = true;
      }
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
    dom.addEventListener("wheel", onWheelCloseMenu, { passive: true });
    dom.addEventListener("contextmenu", onContextMenu);
    window.addEventListener("pointerup", hidePivot);
    window.addEventListener("blur", hidePivot);

    // Navisworks Green Orbit Pivot Sphere Indicator
    const pivotSphere = new THREE.Mesh(
      new THREE.SphereGeometry(0.16, 16, 16),
      new THREE.MeshBasicMaterial({ color: 0x16a34a, depthTest: false })
    );
    pivotSphere.renderOrder = 999;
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

    const grid = new THREE.GridHelper(80, 40, 0x94a3b8, 0xcbd5e1);
    grid.position.y = -0.31;
    scene.add(grid);

    const modelsRoot = new THREE.Group();
    scene.add(modelsRoot);
    modelsRootRef.current = modelsRoot;
    setSceneReady(true);

    const gridLinesGroup = new THREE.Group();
    gridLinesGroup.name = "ifc-grid-lines";
    scene.add(gridLinesGroup);
    gridLinesGroupRef.current = gridLinesGroup;

    const measureGroup = new THREE.Group();
    scene.add(measureGroup);
    measureGroupRef.current = measureGroup;

    // Default Built-In Federated Demo Scene
    const demo = buildDemoBimGroup();
    modelsRoot.add(demo.group);
    setElementIndex(demo.indexEntries);

    const resizeObserver = new ResizeObserver(() => {
      if (!container || !renderer || !camera) return;
      const w = Math.max(1, container.clientWidth);
      const h = Math.max(1, container.clientHeight);
      camera.aspect = w / h;
      camera.updateProjectionMatrix();
      renderer.setSize(w, h);
    });
    resizeObserver.observe(container);

    const walkForward = new THREE.Vector3();
    const walkRight = new THREE.Vector3();
    const walkUp = new THREE.Vector3(0, 1, 0);

    const animate = () => {
      animRef.current = requestAnimationFrame(animate);

      const anim = cameraAnimRef.current;
      if (anim) {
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
          controls.enableDamping = true;
        }
      }

      // Navisworks Walk / Fly via WASD / QE / Arrow Keys
      const keys = pressedKeysRef.current;
      if (keys.size > 0) {
        cameraAnimRef.current = null;
        controls.enableDamping = true;
        const speed = 0.16;
        camera.getWorldDirection(walkForward);
        walkForward.y = 0;
        if (walkForward.lengthSq() > 1e-6) {
          walkForward.normalize();
        } else {
          walkForward.set(0, 0, -1);
        }
        walkRight.crossVectors(walkForward, walkUp).normalize();

        const move = new THREE.Vector3();
        if (keys.has("KeyW") || keys.has("ArrowUp")) move.addScaledVector(walkForward, speed);
        if (keys.has("KeyS") || keys.has("ArrowDown")) move.addScaledVector(walkForward, -speed);
        if (keys.has("KeyD") || keys.has("ArrowRight")) move.addScaledVector(walkRight, speed);
        if (keys.has("KeyA") || keys.has("ArrowLeft")) move.addScaledVector(walkRight, -speed);
        if (keys.has("KeyE") || keys.has("PageUp")) move.y += speed;
        if (keys.has("KeyQ") || keys.has("PageDown")) move.y -= speed;

        if (move.lengthSq() > 0) {
          camera.position.add(move);
          controls.target.add(move);
        }
      }

      if (pivotMarkerRef.current?.visible) {
        const dist = camera.position.distanceTo(pivotMarkerRef.current.position);
        const s = Math.max(0.5, Math.min(4.0, dist * 0.065));
        pivotMarkerRef.current.scale.setScalar(s);
      }

      controls.update();
      camera.updateMatrixWorld();
      if (viewCubeTransformRef.current) {
        viewCubeTransformRef.current.style.transform = threeMatrixInverseToCss3d(
          camera.matrixWorldInverse.elements
        );
      }
      renderer.render(scene, camera);
      projectPinsToScreen();
    };
    animate();

    return () => {
      setSceneReady(false);
      restoredModelIdsRef.current.clear();
      sceneAnchorRef.current = { x: 0, y: 0, z: 0 };
      cancelAnimationFrame(animRef.current);
      resizeObserver.disconnect();
      dom.removeEventListener("pointerdown", onPointerDownCapture, { capture: true });
      dom.removeEventListener("mousedown", onMouseDownBlockMiddle);
      dom.removeEventListener("auxclick", onAuxClick);
      dom.removeEventListener("wheel", onWheelCloseMenu);
      dom.removeEventListener("contextmenu", onContextMenu);
      window.removeEventListener("pointerup", hidePivot);
      window.removeEventListener("blur", hidePivot);
      controls.dispose();
      renderer.dispose();
      if (renderer.domElement.parentNode === container) {
        container.removeChild(renderer.domElement);
      }
    };
  }, [projectPinsToScreen, raycastSurfaceAtClient, handleZoomExtents, selectHitObject]);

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
        handleResetView();
        return;
      }

      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const keyLower = e.key.toLowerCase();
      if (keyLower === "b") {
        setSectionBoxOn((v) => !v);
      } else if (keyLower === "i") {
        setIsolateOn((v) => !v);
      } else if (keyLower === "m") {
        setMeasureOn((v) => {
          if (v && measureGroupRef.current) {
            measureGroupRef.current.clear();
            setMeasurePts([]);
            setMeasureDistM(null);
          }
          return !v;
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
    const hiddenSet = new Set(hiddenElementKeys);
    const targetRefIds = new Set(
      (selectedIssue?.elementRefs ?? []).map((r) => String(r.elementId))
    );

    // Build Section Box 6 Planes if active
    let activePlanes: THREE.Plane[] = [];
    if (sectionHelperRef.current) {
      scene.remove(sectionHelperRef.current);
      sectionHelperRef.current.dispose();
      sectionHelperRef.current = null;
    }

    if (sectionBoxOn) {
      let cx = 11;
      let cy = 2.5;
      let cz = -8;
      let halfX = 3.2;
      let halfY = 2.8;
      let halfZ = 3.2;

      if (pickedElement && selectedMeshCenterRef.current) {
        cx = selectedMeshCenterRef.current.x;
        cy = selectedMeshCenterRef.current.y;
        cz = selectedMeshCenterRef.current.z;
      } else if (selectedIssue?.pinMetersX != null && selectedIssue?.pinMetersY != null) {
        const p3 = toScenePoint(
          { x: selectedIssue.pinMetersX, y: selectedIssue.pinMetersY, z: selectedIssue.pinMetersZ ?? 2.5 },
          originOffset
        );
        cx = p3.x;
        cy = p3.y;
        cz = p3.z;
      } else if (activeRoomCutId && selectedRoom) {
        halfX = 5.0;
        halfZ = 5.0;
      }

      const box = new THREE.Box3(
        new THREE.Vector3(cx - halfX, cy - halfY, cz - halfZ),
        new THREE.Vector3(cx + halfX, cy + halfY, cz + halfZ)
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
    }
    clipPlanesRef.current = activePlanes;

    modelsRoot.traverse((obj) => {
      if (!(obj instanceof THREE.Mesh)) return;
      const ud = obj.userData as {
        modelId?: string;
        discipline?: string;
        expressId?: number;
        revitElementId?: string;
        origMaterial?: THREE.Material;
      };
      const discOk = ud.discipline ? activeDisciplines[ud.discipline] !== false : true;
      const modOk = ud.modelId && modelVis.has(ud.modelId) ? modelVis.get(ud.modelId) !== false : true;
      const elemKey = makeElementKey(ud.modelId, ud.expressId);
      const notHidden = elemKey ? !hiddenSet.has(elemKey) : true;
      obj.visible = discOk && modOk && notHidden;

      const origMat = ud.origMaterial;
      if (!origMat) return;

      const isPicked = Boolean(
        pickedElement && pickedElement.expressId === ud.expressId && pickedElement.modelId === ud.modelId
      );
      const isTarget =
        isPicked ||
        (ud.revitElementId && targetRefIds.has(ud.revitElementId)) ||
        (ud.expressId != null && targetRefIds.has(String(ud.expressId)));

      if (isolateOn && (targetRefIds.size > 0 || pickedElement)) {
        if (isTarget) {
          const hl = new THREE.MeshStandardMaterial({
            color: 0x0f6cbd,
            emissive: 0x0b5aa0,
            emissiveIntensity: 0.35,
            clippingPlanes: activePlanes,
          });
          obj.material = hl;
        } else {
          const ghost = new THREE.MeshStandardMaterial({
            color: 0xcbd5e1,
            transparent: true,
            opacity: 0.12,
            depthWrite: false,
            clippingPlanes: activePlanes,
          });
          obj.material = ghost;
        }
      } else if (isPicked) {
        obj.material = new THREE.MeshStandardMaterial({
          color: 0x0f6cbd,
          emissive: 0x0b5aa0,
          emissiveIntensity: 0.22,
          clippingPlanes: activePlanes,
        });
      } else {
        if (origMat instanceof THREE.MeshStandardMaterial || origMat instanceof THREE.MeshLambertMaterial) {
          origMat.clippingPlanes = activePlanes;
          origMat.needsUpdate = true;
        }
        obj.material = origMat;
      }
    });
  }, [activeDisciplines, federatedModels, hiddenElementKeys, sectionBoxOn, isolateOn, selectedIssue, pickedElement, originOffset, activeRoomCutId, selectedRoom, sceneAnchorVersion, toScenePoint]);

  // Render 3D IfcGrid lines + canvas-sprite AxisTag bubbles (A, B, 1, 2)
  useEffect(() => {
    const grp = gridLinesGroupRef.current;
    if (!grp) return;

    // Dispose old grid geometries/materials/textures cleanly
    grp.traverse((obj) => {
      if (obj instanceof THREE.Line) {
        obj.geometry.dispose();
        if (Array.isArray(obj.material)) obj.material.forEach((m) => m.dispose());
        else obj.material.dispose();
      } else if (obj instanceof THREE.Sprite) {
        const mat = obj.material as THREE.SpriteMaterial;
        mat.map?.dispose();
        mat.dispose();
      }
    });
    grp.clear();

    if (!show3dGrids || ifcGridAxes.length === 0) return;

    const yGrid = Math.max(-0.2, cutElevationM);
    const makeBubbleSprite = (tag: string, pos: THREE.Vector3) => {
      const canvas = document.createElement("canvas");
      canvas.width = 64;
      canvas.height = 64;
      const ctx = canvas.getContext("2d");
      if (!ctx) return null;
      ctx.beginPath();
      ctx.arc(32, 32, 26, 0, Math.PI * 2);
      ctx.fillStyle = "#FFFFFF";
      ctx.fill();
      ctx.lineWidth = 4;
      ctx.strokeStyle = "#0F6CBD";
      ctx.stroke();
      ctx.fillStyle = "#0B5AA0";
      ctx.font = "bold 28px Segoe UI, sans-serif";
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(tag.slice(0, 4), 32, 33);

      const tex = new THREE.CanvasTexture(canvas);
      const mat = new THREE.SpriteMaterial({ map: tex, depthTest: false });
      const sp = new THREE.Sprite(mat);
      sp.position.copy(pos);
      sp.scale.set(1.2, 1.2, 1.2);
      sp.renderOrder = 990;
      return sp;
    };

    for (const ax of ifcGridAxes) {
      const a = toScenePoint({ x: ax.p1.x, y: ax.p1.y, z: yGrid }, originOffset);
      const b = toScenePoint({ x: ax.p2.x, y: ax.p2.y, z: yGrid }, originOffset);
      const p1 = new THREE.Vector3(a.x, a.y, a.z);
      const p2 = new THREE.Vector3(b.x, b.y, b.z);

      const geom = new THREE.BufferGeometry().setFromPoints([p1, p2]);
      const mat = new THREE.LineDashedMaterial({
        color: 0x0f6cbd,
        dashSize: 0.8,
        gapSize: 0.4,
        transparent: true,
        opacity: 0.72,
      });
      const line = new THREE.Line(geom, mat);
      line.computeLineDistances();
      grp.add(line);

      const sp1 = makeBubbleSprite(ax.tag, p1);
      if (sp1) grp.add(sp1);
    }
  }, [show3dGrids, ifcGridAxes, cutElevationM, originOffset, sceneAnchorVersion, toScenePoint]);

  // Helper: Focus Camera on Selected Issue or Preset
  const flyToPoint = (target: THREE.Vector3, offset: THREE.Vector3) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;
    ctrl.target.copy(target);
    cam.position.copy(target).add(offset);
    ctrl.update();
  };

  const handleFocusElement = (targetElementKey: string | null, fallbackPoint: THREE.Vector3 | null) => {
    const modelsRoot = modelsRootRef.current;
    if (targetElementKey && modelsRoot) {
      const box = new THREE.Box3();
      modelsRoot.traverse((obj) => {
        if (!(obj instanceof THREE.Mesh) || !obj.visible) return;
        const ud = obj.userData as { modelId?: string; expressId?: number };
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

  const handleFocusIssue = () => {
    if (!selectedIssue || selectedIssue.pinMetersX == null || selectedIssue.pinMetersY == null) return;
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

  const handleCameraPreset = (preset: "iso" | "top" | "front") => {
    const ctrl = controlsRef.current;
    const target = ctrl ? ctrl.target.clone() : new THREE.Vector3(11, 2, -8);
    if (preset === "iso") flyToPoint(target, new THREE.Vector3(14, 11, 14));
    if (preset === "top") flyToPoint(target, new THREE.Vector3(0, 26, 0.01));
    if (preset === "front") flyToPoint(target, new THREE.Vector3(0, 2, 22));
  };

  // Load real .ifc or .bimfrag file into Three.js + IndexedDB
  const mountParsedIfc = async (
    modelId: string,
    modelName: string,
    fileHash: string,
    buffer: ArrayBuffer,
    options?: { skipRegister?: boolean; skipCacheWrite?: boolean; initialVisible?: boolean }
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
      ifcTypeName: string;
      elemName: string;
    }

    const rawMeshes: RawMeshItem[] = [];
    const modelGroup = new THREE.Group();
    modelGroup.name = modelId;
    const extractedIndex: IfcElementIndexEntry[] = [];
    const seenExpressIds = new Set<number>();
    let extractedMeta: { gridAxes: IfcGridAxisLine[]; storeys: IfcStoreyInfo[] } | null = null;

    try {
      ifcApi.StreamAllMeshes(
        modelHandle,
        (flatMesh) => {
          const expId = flatMesh.expressID;
          let ifcTypeName = "IfcProduct";
          let revitTag = "";
          let globalId = "";
          let elemName = "";

          if (!seenExpressIds.has(expId)) {
            seenExpressIds.add(expId);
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
          }

          const discipline = inferDiscipline(ifcTypeName);
          if (!extractedIndex.some((e) => e.expressId === expId)) {
            extractedIndex.push({
              expressId: expId,
              revitElementId: revitTag || undefined,
              globalId: globalId || undefined,
              ifcType: ifcTypeName,
              name: elemName || undefined,
              discipline,
              modelId,
            });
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

    const hasExistingRealModel = modelsRoot.children.some((c) => c.name !== "model-demo-federated");
    const ancCur = sceneAnchorRef.current;
    if (
      !hasExistingRealModel &&
      ancCur.x === 0 &&
      ancCur.y === 0 &&
      ancCur.z === 0 &&
      Math.hypot(medX, medY, medZ) > 500
    ) {
      sceneAnchorRef.current = { x: medX, y: medY, z: medZ };
      setSceneAnchorVersion((v) => v + 1);
    }

    const anc = sceneAnchorRef.current;
    for (const rm of rawMeshes) {
      const bufGeom = new THREE.BufferGeometry();
      bufGeom.setAttribute("position", new THREE.BufferAttribute(rm.pos, 3));
      bufGeom.setAttribute("normal", new THREE.BufferAttribute(rm.norm, 3));
      bufGeom.setIndex(new THREE.BufferAttribute(rm.idxCopy, 1));

      const mat = new THREE.MeshStandardMaterial({
        color: new THREE.Color(rm.r, rm.g, rm.b),
        transparent: rm.opacity < 0.99,
        opacity: rm.opacity,
        roughness: 0.65,
        side: THREE.DoubleSide,
      });

      const rebasedMat = rm.matArr.slice();
      rebasedMat[12] -= anc.x;
      rebasedMat[13] -= anc.y;
      rebasedMat[14] -= anc.z;

      const mesh = new THREE.Mesh(bufGeom, mat);
      mesh.applyMatrix4(new THREE.Matrix4().fromArray(rebasedMat));
      mesh.userData = {
        modelId,
        discipline: rm.discipline,
        expressId: rm.expId,
        revitElementId: rm.revitTag,
        ifcType: rm.ifcTypeName,
        name: rm.elemName,
        origMaterial: mat,
      };
      modelGroup.add(mesh);
    }

    if (extractedMeta && (extractedMeta.gridAxes.length > 0 || extractedMeta.storeys.length > 0)) {
      onIfcMetadataExtracted?.(extractedMeta);
      if (extractedMeta.storeys.length > 0) {
        setCutElevationM(extractedMeta.storeys[0].elevationMeters);
        setCutStoreyName(extractedMeta.storeys[0].name);
      }
    }

    // Remove demo placeholder once real federated IFC loads
    const demoGroup = modelsRoot.getObjectByName("model-demo-federated");
    if (demoGroup) {
      modelsRoot.remove(demoGroup);
    }
    if (options?.initialVisible === false) {
      modelGroup.visible = false;
    }
    modelsRoot.add(modelGroup);

    // Cache IFC payload in IndexedDB keyed by fileHash for instant repeat visits
    if (!options?.skipCacheWrite) {
      await putCachedFrag({
        fileHash,
        modelKey: modelName,
        name: modelName,
        discipline: "FEDERATED",
        versionTag: "V1",
        sizeBytes: buffer.byteLength,
        sourceKind: "ifc",
        ifcBytes: buffer,
        elementIndex: extractedIndex,
        cachedAtUtc: new Date().toISOString(),
      });
      await clearOldFragVersions(modelName, fileHash);
    }

    // Frame loaded model bounding box (outlier-resilient + dynamic camera near/far)
    frameCameraToRoot(modelsRoot, cam, ctrl);

    setElementIndex((prev) => [...prev.filter((e) => e.modelId !== "demo-federated"), ...extractedIndex]);
    if (!options?.skipRegister) {
      onRegisterModel(
        {
          id: modelId,
          name: modelName,
          discipline: "FEDERATED",
          versionTag: `V${federatedModels.length + 1}`,
          fileHash,
          sizeBytes: buffer.byteLength,
          visible: true,
          elementCount: extractedIndex.length,
          sourceKind: "ifc",
        },
        extractedIndex
      );
    }
  };

  const mountParsedIfcRef = useRef(mountParsedIfc);
  mountParsedIfcRef.current = mountParsedIfc;

  // Auto-restore persisted IFC models from IndexedDB when reopening workspace
  useEffect(() => {
    if (!sceneReady || !modelsRootRef.current) return;
    const pending = federatedModels.filter(
      (m) =>
        m.sourceKind !== "demo" &&
        Boolean(m.fileHash) &&
        !restoredModelIdsRef.current.has(m.id) &&
        !modelsRootRef.current?.getObjectByName(m.id)
    );
    if (pending.length === 0) return;

    let cancelled = false;
    (async () => {
      for (const mdl of pending) {
        if (cancelled) break;
        restoredModelIdsRef.current.add(mdl.id);
        try {
          const cached = await getCachedFrag(mdl.fileHash);
          if (!cancelled && cached?.ifcBytes) {
            setLoadingMsg(
              isTH
                ? `กำลังคืนค่า ${mdl.name} จาก IndexedDB...`
                : `Restoring ${mdl.name} from IndexedDB...`
            );
            await mountParsedIfcRef.current(mdl.id, mdl.name, mdl.fileHash, cached.ifcBytes, {
              skipRegister: true,
              skipCacheWrite: true,
              initialVisible: mdl.visible,
            });
          }
        } catch {
          // ignore corrupted or missing cache entry
        }
      }
      if (!cancelled) setLoadingMsg("");
    })();

    return () => {
      cancelled = true;
    };
  }, [sceneReady, federatedModels, isTH]);

  const handleUploadIfcOrFrag = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;

    setIfcError("");
    setLoadingMsg(isTH ? `กำลังโหลด ${file.name}...` : `Loading ${file.name}...`);
    try {
      const buf = await file.arrayBuffer();
      const fileHash = await computeSha256Hex(buf);
      const cached = await getCachedFrag(fileHash);
      const modelId = `mdl-${fileHash.slice(0, 10)}`;

      if (file.name.toLowerCase().endsWith(".bimfrag") || file.name.toLowerCase().endsWith(".zip")) {
        const zip = await JSZip.loadAsync(buf);
        const ifcEntry = Object.values(zip.files).find((f) => f.name.toLowerCase().endsWith(".ifc"));
        if (ifcEntry) {
          const innerBuf = await ifcEntry.async("arraybuffer");
          await mountParsedIfc(modelId, file.name, fileHash, innerBuf);
        } else {
          throw new Error(".bimfrag archive missing embedded model geometry.");
        }
      } else {
        const useBuf = cached?.ifcBytes ?? buf;
        await mountParsedIfc(modelId, file.name, fileHash, useBuf);
      }
      setLoadingMsg("");
    } catch (err) {
      console.error("[TrackAViewport] IFC load failed:", err);
      const msg = err instanceof Error ? err.message : "Failed to load .ifc/.bimfrag";
      setIfcError(msg);
      setLoadingMsg("");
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

  const handleCanvasClick = (e: React.MouseEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;

    if (leftDownPosRef.current) {
      const moved = Math.hypot(
        e.clientX - leftDownPosRef.current.x,
        e.clientY - leftDownPosRef.current.y
      );
      if (moved > 5) return;
    }

    const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
    if (!hit) {
      if (!measureOn) {
        setPickedElement(null);
        selectedMeshCenterRef.current = null;
      }
      return;
    }

    if (measureOn && measureGroupRef.current) {
      const pt = hit.point.clone();
      const nextPts = measurePts.length >= 2 ? [pt] : [...measurePts, pt];
      setMeasurePts(nextPts);
      measureGroupRef.current.clear();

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
      return;
    }

    selectHitObject(hit);
  };

  const handleCaptureSnapshot = () => {
    const renderer = rendererRef.current;
    const scene = sceneRef.current;
    const cam = cameraRef.current;
    if (!renderer || !scene || !cam) return;
    renderer.render(scene, cam);
    const dataUrl = renderer.domElement.toDataURL("image/png");
    onCaptureAfter(dataUrl);
  };

  const handleCapture2dFloorPlan = (elevationM: number, cutHeightM: number, storeyName?: string) => {
    const renderer = rendererRef.current;
    const scene = sceneRef.current;
    const cam = cameraRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!renderer || !scene || !cam || !modelsRoot || !onGenerate2dPlanFrom3d) return;

    const box = computeRobustBounds(modelsRoot);
    for (const ax of ifcGridAxes) {
      const p1 = toScenePoint({ x: ax.p1.x, y: ax.p1.y, z: elevationM }, originOffset);
      const p2 = toScenePoint({ x: ax.p2.x, y: ax.p2.y, z: elevationM }, originOffset);
      box.expandByPoint(new THREE.Vector3(p1.x, p1.y, p1.z));
      box.expandByPoint(new THREE.Vector3(p2.x, p2.y, p2.z));
    }

    if (box.isEmpty()) {
      box.setFromCenterAndSize(new THREE.Vector3(12, 2, -9), new THREE.Vector3(24, 6, 18));
    }

    const center = new THREE.Vector3();
    const size = new THREE.Vector3();
    box.getCenter(center);
    box.getSize(size);

    const aspect = 100 / 62;
    const rawW = Math.max(4, size.x) * 1.14;
    const rawH = Math.max(4, size.z) * 1.14;
    let worldW = rawW;
    let worldH = rawH;
    if (worldW / worldH < aspect) {
      worldW = worldH * aspect;
    } else {
      worldH = worldW / aspect;
    }

    const halfW = worldW / 2;
    const halfH = worldH / 2;
    const orthoCam = new THREE.OrthographicCamera(
      -halfW,
      halfW,
      halfH,
      -halfH,
      0.1,
      Math.max(200, size.y + 120)
    );
    orthoCam.position.set(center.x, box.max.y + 40, center.z);
    orthoCam.up.set(0, 0, -1);
    orthoCam.lookAt(center.x, 0, center.z);
    orthoCam.updateMatrixWorld();

    // Save scene state before temporary top section cut
    const prevBg = scene.background;
    const prevPivotVis = pivotMarkerRef.current?.visible ?? false;
    const prevSecVis = sectionHelperRef.current?.visible ?? false;
    const prevGridVis = gridLinesGroupRef.current?.visible ?? true;
    const hiddenHelpers: THREE.Object3D[] = [];
    scene.traverse((o) => {
      if (o instanceof THREE.GridHelper && o.visible) {
        o.visible = false;
        hiddenHelpers.push(o);
      }
    });

    const cutTopY = elevationM - sceneAnchorRef.current.y + Math.max(0.2, cutHeightM);
    const cutBotY = elevationM - sceneAnchorRef.current.y - 0.35;
    const planClipPlanes = [
      new THREE.Plane(new THREE.Vector3(0, -1, 0), cutTopY),
      new THREE.Plane(new THREE.Vector3(0, 1, 0), -cutBotY),
    ];

    const savedMaterials: Array<{ mat: THREE.Material; planes: THREE.Plane[] | null }> = [];
    modelsRoot.traverse((obj) => {
      if (!(obj instanceof THREE.Mesh)) return;
      const mat = obj.material;
      if (mat instanceof THREE.Material) {
        savedMaterials.push({ mat, planes: mat.clippingPlanes ?? null });
        mat.clippingPlanes = planClipPlanes;
        mat.needsUpdate = true;
      }
    });

    const prevSize = new THREE.Vector2();
    renderer.getSize(prevSize);

    try {
      scene.background = new THREE.Color(0xffffff);
      if (pivotMarkerRef.current) pivotMarkerRef.current.visible = false;
      if (sectionHelperRef.current) sectionHelperRef.current.visible = false;
      if (gridLinesGroupRef.current) gridLinesGroupRef.current.visible = false;

      renderer.setSize(1613, 1000, false);
      renderer.render(scene, orthoCam);
      const imageDataUrl = renderer.domElement.toDataURL("image/png");

      const topLeftBim = fromScenePoint(
        { x: center.x - halfW, y: elevationM - sceneAnchorRef.current.y, z: center.z - halfH },
        originOffset
      );
      const botRightBim = fromScenePoint(
        { x: center.x + halfW, y: elevationM - sceneAnchorRef.current.y, z: center.z + halfH },
        originOffset
      );
      const boundsMeters = {
        minX: Math.min(topLeftBim.x, botRightBim.x),
        maxX: Math.max(topLeftBim.x, botRightBim.x),
        minY: Math.min(topLeftBim.y, botRightBim.y),
        maxY: Math.max(topLeftBim.y, botRightBim.y),
      };
      const { calibration, scale } = computePlanCalibrationFromBounds(boundsMeters, aspect);

      setCutPlanOpen(false);
      onGenerate2dPlanFrom3d({
        imageDataUrl,
        elevationMeters: elevationM,
        cutHeightMeters: cutHeightM,
        boundsMeters,
        calibration,
        scale,
        gridAxes: ifcGridAxes,
        storeyName: storeyName || cutStoreyName || undefined,
      });
    } finally {
      scene.background = prevBg;
      if (pivotMarkerRef.current) pivotMarkerRef.current.visible = prevPivotVis;
      if (sectionHelperRef.current) sectionHelperRef.current.visible = prevSecVis;
      if (gridLinesGroupRef.current) gridLinesGroupRef.current.visible = prevGridVis;
      for (const h of hiddenHelpers) h.visible = true;
      for (const entry of savedMaterials) {
        entry.mat.clippingPlanes = entry.planes;
        entry.mat.needsUpdate = true;
      }
      renderer.setSize(Math.max(1, prevSize.x), Math.max(1, prevSize.y), false);
      renderer.render(scene, cam);
    }
  };

  const matchedIndexEntry = useMemo(() => {
    if (!selectedIssue) return pickedElement;
    const refIds = new Set(selectedIssue.elementRefs.map((r) => String(r.elementId)));
    return (
      elementIndex.find(
        (el) => (el.revitElementId && refIds.has(el.revitElementId)) || refIds.has(String(el.expressId))
      ) ?? pickedElement
    );
  }, [selectedIssue, elementIndex, pickedElement]);

  return (
    <section className="flex min-h-[420px] flex-col overflow-hidden rounded-lg border border-bim-line bg-bim-surface lg:h-full">
      {/* Toolbar */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3 py-2">
        <div className="flex flex-wrap items-center gap-1.5">
          <span className="text-xs font-bold text-bim-ink">
            🧊 {isTH ? "โมเดล 3D Track A (.ifc / .frag)" : "3D Track A (.ifc / .frag)"}
          </span>
          <span className="rounded-full bg-bim-successSoft px-2 py-0.5 text-[10px] font-bold text-bim-success">
            WebGL2 $0
          </span>
          {loadingMsg && (
            <span className="rounded-full bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
              {loadingMsg}
            </span>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          {!isReadOnly && (
            <label className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
              📦 {isTH ? "เปิดไฟล์ .ifc / .bimfrag" : "Load .ifc / .bimfrag"}
              <input type="file" accept=".ifc,.bimfrag,.zip" className="hidden" onChange={handleUploadIfcOrFrag} />
            </label>
          )}
          <button
            type="button"
            onClick={() => setSectionBoxOn(!sectionBoxOn)}
            title="Section Box (B)"
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              sectionBoxOn
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            ✂ Section Box (B)
          </button>
          <button
            type="button"
            onClick={() => setIsolateOn(!isolateOn)}
            title="Isolate / Hide Unselected (I / Reset: Esc)"
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              isolateOn
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            🎯 Isolate (I)
          </button>
          <button
            type="button"
            onClick={() => {
              const next = !measureOn;
              setMeasureOn(next);
              if (!next && measureGroupRef.current) {
                measureGroupRef.current.clear();
                setMeasurePts([]);
                setMeasureDistM(null);
              }
            }}
            title="Measure Point-to-Point (M)"
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              measureOn
                ? "border-bim-warn bg-bim-warnSoft text-bim-warn"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            📏 Measure (M)
          </button>
          <button
            type="button"
            onClick={() => setShow3dGrids((v) => !v)}
            title={isTH ? "แสดง/ซ่อนเส้น Grid Line จาก .ifc ใน 3D" : "Toggle IFC Grid Lines in 3D"}
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              show3dGrids
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            ⊞ Grids ({ifcGridAxes.length})
          </button>
          {!isReadOnly && onGenerate2dPlanFrom3d && (
            <button
              type="button"
              onClick={() => setCutPlanOpen((v) => !v)}
              title={isTH ? "ตัดแปลน 2D จากโมเดล .ifc พร้อม Grid Line และพิกัดตรง 3D" : "Generate calibrated 2D Floor Plan cut from 3D (.ifc)"}
              className={`h-7 rounded border px-2 text-[11px] font-semibold ${
                cutPlanOpen
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-lineStrong bg-bim-surface text-bim-brandDark hover:bg-bim-brandSoft"
              }`}
            >
              📐 {isTH ? "ตัดแปลน 2D" : "Cut 2D Plan"}
            </button>
          )}
          <button
            type="button"
            onClick={handleZoomExtents}
            title="Zoom All (Home or Double-Click Middle)"
            className="h-7 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink2 hover:bg-bim-surfaceAlt"
          >
            ⛶ Zoom All (Home)
          </button>
          {!isReadOnly && selectedIssue && (
            <button
              type="button"
              onClick={handleCaptureSnapshot}
              className="h-7 rounded bg-bim-brand px-2.5 text-[11px] font-semibold text-white hover:bg-bim-brandDark"
            >
              📸 {isTH ? "แคปเป็นภาพ After" : "Capture After"}
            </button>
          )}
        </div>
      </div>

      {ifcError && (
        <div className="flex shrink-0 items-center justify-between gap-2 border-b border-bim-danger/30 bg-bim-dangerSoft px-3 py-1.5 text-xs font-medium text-bim-danger">
          <span>❌ {ifcError}</span>
          <button
            type="button"
            onClick={() => setIfcError("")}
            className="shrink-0 rounded px-1.5 py-0.5 font-bold hover:bg-white/70"
          >
            ✕
          </button>
        </div>
      )}

      {/* Discipline + Camera Strip */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-b border-bim-line bg-white px-3 py-1.5 text-[11px]">
        <div className="flex flex-wrap items-center gap-1">
          {["AR", "ST", "MEP", "HVAC", "FP"].map((d) => (
            <button
              key={d}
              type="button"
              onClick={() => setActiveDisciplines((p) => ({ ...p, [d]: !p[d] }))}
              className={`rounded-full border px-2 py-0.5 text-[10px] font-bold ${
                activeDisciplines[d]
                  ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                  : "border-bim-lineStrong bg-bim-neutralSoft text-bim-ink3 line-through"
              }`}
            >
              {d}
            </button>
          ))}
          {federatedModels.map((m) => (
            <button
              key={m.id}
              type="button"
              onClick={() => onToggleModelVisible(m.id)}
              title={`${m.name} (${m.versionTag})`}
              className={`max-w-[140px] truncate rounded border px-2 py-0.5 text-[10px] font-semibold ${
                m.visible
                  ? "border-bim-success bg-bim-successSoft text-bim-success"
                  : "border-bim-line bg-bim-surfaceAlt text-bim-ink3"
              }`}
            >
              {m.visible ? "👁" : "🚫"} {m.name}
            </button>
          ))}
          {hiddenElementKeys.length > 0 && (
            <button
              type="button"
              onClick={() => setHiddenElementKeys([])}
              title={isTH ? "แสดงชิ้นงานที่ถูกซ่อนทั้งหมด (Esc)" : "Unhide all hidden elements (Esc)"}
              className="rounded border border-bim-warn bg-bim-warnSoft px-2 py-0.5 text-[10px] font-bold text-bim-warn hover:bg-bim-surfaceAlt"
            >
              👁 {isTH ? "แสดงที่ซ่อนทั้งหมด" : "Unhide All"} ({hiddenElementKeys.length})
            </button>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-1">
          <button type="button" onClick={() => handleCameraPreset("iso")} className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Iso
          </button>
          <button type="button" onClick={() => handleCameraPreset("top")} className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Top
          </button>
          <button type="button" onClick={() => handleCameraPreset("front")} className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Front
          </button>
          <button type="button" onClick={handleFocusIssue} className="rounded border border-bim-brand bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
            🎯 Focus Issue
          </button>
          <button type="button" onClick={() => setShowOriginCalib(!showOriginCalib)} className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            🧭 Origin
          </button>
          <button type="button" onClick={handleExportBimfrag} className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            💾 Index
          </button>
        </div>
      </div>

      {showOriginCalib && (
        <div className="flex shrink-0 flex-wrap items-center gap-2 border-b border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[11px]">
          <span className="font-bold text-bim-ink">Z-Up → Y-Up Origin Offset:</span>
          {(["x", "y", "z", "rotDeg"] as const).map((k) => (
            <label key={k} className="flex items-center gap-1">
              <span>{k === "rotDeg" ? "θ°" : `Δ${k.toUpperCase()}(m)`}</span>
              <input
                type="number"
                step={k === "rotDeg" ? 1 : 0.5}
                value={originOffset[k]}
                onChange={(e) => onChangeOriginOffset({ ...originOffset, [k]: Number(e.target.value) })}
                className="h-6 w-16 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
              />
            </label>
          ))}
          <button
            type="button"
            onClick={() => onChangeOriginOffset(DEFAULT_ORIGIN_OFFSET)}
            className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[10.5px] font-semibold"
          >
            Reset
          </button>
        </div>
      )}

      {cutPlanOpen && onGenerate2dPlanFrom3d && (
        <div className="flex shrink-0 flex-wrap items-center gap-2 border-b border-bim-line bg-bim-brandSoft px-3 py-1.5 text-[11px]">
          <span className="font-bold text-bim-brandDark">
            📐 {isTH ? "ตัดแปลน 2D จาก 3D (.ifc):" : "2D Orthographic Section Cut:"}
          </span>
          {ifcStoreys.length > 0 && (
            <label className="flex items-center gap-1">
              <span className="text-bim-ink2">{isTH ? "ชั้น (.ifc):" : "Storey:"}</span>
              <select
                value={cutElevationM}
                onChange={(e) => {
                  const elev = Number(e.target.value);
                  setCutElevationM(elev);
                  const found = ifcStoreys.find((s) => Math.abs(s.elevationMeters - elev) < 1e-3);
                  setCutStoreyName(found?.name ?? "");
                }}
                className="h-6 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px] font-semibold text-bim-ink"
              >
                {ifcStoreys.map((s) => (
                  <option key={s.expressId} value={s.elevationMeters}>
                    {s.name} ({s.elevationMeters.toFixed(2)}m)
                  </option>
                ))}
              </select>
            </label>
          )}
          <label className="flex items-center gap-1">
            <span>{isTH ? "ระดับฐาน (m):" : "Base Z (m):"}</span>
            <input
              type="number"
              step="0.2"
              value={cutElevationM}
              onChange={(e) => setCutElevationM(Number(e.target.value))}
              className="h-6 w-16 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
            />
          </label>
          <label className="flex items-center gap-1">
            <span>{isTH ? "ความสูงตัด (+m):" : "Cut Offset (+m):"}</span>
            <input
              type="number"
              step="0.2"
              min="0.3"
              max="5"
              value={cutOffsetM}
              onChange={(e) => setCutOffsetM(Number(e.target.value))}
              className="h-6 w-16 rounded border border-bim-lineStrong bg-white px-1.5 text-[11px]"
            />
          </label>
          <button
            type="button"
            onClick={() => handleCapture2dFloorPlan(cutElevationM, cutOffsetM, cutStoreyName)}
            className="h-6 rounded bg-bim-brand px-2.5 text-[11px] font-semibold text-white hover:bg-bim-brandDark"
          >
            ✓ {isTH ? "สร้างแปลน 2D + Grid Line" : "Generate 2D Plan + Grids"}
          </button>
          <button
            type="button"
            onClick={() => setCutPlanOpen(false)}
            className="h-6 rounded border border-bim-lineStrong bg-white px-2 text-[11px]"
          >
            ✕
          </button>
        </div>
      )}

      {/* WebGL2 Canvas + Synchronized 3D Issue Pushpin Overlay */}
      <div className="relative min-h-[280px] flex-1 overflow-hidden">
        <div
          ref={mountRef}
          onClick={handleCanvasClick}
          className={`h-full w-full ${measureOn ? "cursor-crosshair" : "cursor-default"}`}
        />

        {screenPins.map((sp) => {
          if (!sp.visible) return null;
          const isSel = sp.issue.id === selectedIssue?.id;
          const bg = PIN_COLOR_HEX[sp.issue.status] ?? "#0F6CBD";
          return (
            <button
              key={sp.issue.id}
              type="button"
              onClick={(ev) => {
                ev.stopPropagation();
                onSelectIssue(sp.issue.id);
              }}
              title={`${sp.issue.displayId} · ${sp.issue.title}`}
              style={{
                left: `${sp.x}px`,
                top: `${sp.y}px`,
                backgroundColor: bg,
                transform: "translate(-50%, -100%)",
              }}
              className={`absolute z-10 rounded-full border-2 border-white px-1.5 py-0.5 text-[10px] font-bold text-white shadow ${
                isSel ? "ring-2 ring-bim-brand ring-offset-1" : "opacity-90 hover:opacity-100"
              }`}
            >
              {sp.issue.displayId.replace(/^ISSUE-0*/i, "#") || "•"}
            </button>
          );
        })}

        {measureDistM != null && (
          <div className="absolute left-3 top-3 z-20 rounded-md border border-bim-warn bg-bim-warnSoft px-3 py-1 text-xs font-bold text-bim-warn shadow">
            📏 Distance: {measureDistM} m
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
              {contextMenu.targetLabel
                ? `🧱 ${contextMenu.targetLabel}`
                : `🧊 ${isTH ? "มุมมอง 3D (Navisworks)" : "3D Viewport (Navisworks)"}`}
            </div>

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
              <span>🎯 {isTH ? "ซูมไปที่ชิ้นงานที่เลือก" : "Focus on Selected"}</span>
            </button>

            <button
              type="button"
              role="menuitem"
              disabled={!contextMenu.targetElementKey}
              onClick={() => handleHideElement(contextMenu.targetElementKey)}
              className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark disabled:cursor-not-allowed disabled:text-bim-ink3 disabled:hover:bg-transparent"
            >
              <span>👁 {isTH ? "ซ่อนชิ้นงานนี้" : "Hide Selected Element"}</span>
            </button>

            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setIsolateOn((v) => !v);
                setContextMenu(null);
              }}
              className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                isolateOn ? "bg-bim-brandSoft/60 text-bim-brandDark" : ""
              }`}
            >
              <span>
                🎯{" "}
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

            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setSectionBoxOn((v) => !v);
                setContextMenu(null);
              }}
              className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                sectionBoxOn ? "bg-bim-brandSoft/60 text-bim-brandDark" : ""
              }`}
            >
              <span>
                ✂{" "}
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

            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setMeasureOn((v) => {
                  if (v && measureGroupRef.current) {
                    measureGroupRef.current.clear();
                    setMeasurePts([]);
                    setMeasureDistM(null);
                  }
                  return !v;
                });
                setContextMenu(null);
              }}
              className={`flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark ${
                measureOn ? "bg-bim-warnSoft text-bim-warn" : ""
              }`}
            >
              <span>
                📏{" "}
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

            <div className="my-1 border-t border-bim-line" />

            <button
              type="button"
              role="menuitem"
              onClick={() => {
                handleZoomExtents();
                setContextMenu(null);
              }}
              className="flex w-full items-center justify-between px-3 py-1.5 text-left font-medium hover:bg-bim-brandSoft hover:text-bim-brandDark"
            >
              <span>⛶ {isTH ? "ซูมเต็มโมเดล" : "Zoom All"}</span>
              <span className="font-mono text-[10px] text-bim-ink3">Home</span>
            </button>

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

            {!isReadOnly && selectedIssue && (
              <>
                <div className="my-1 border-t border-bim-line" />
                <button
                  type="button"
                  role="menuitem"
                  onClick={() => {
                    setContextMenu(null);
                    handleCaptureSnapshot();
                  }}
                  className="flex w-full items-center justify-between px-3 py-1.5 text-left font-semibold text-bim-brandDark hover:bg-bim-brandSoft"
                >
                  <span>📸 {isTH ? "แคปเป็นภาพ After" : "Capture as After Photo"}</span>
                </button>
              </>
            )}
          </div>
        )}
      </div>

      {/* Bottom Element Lookup & Coordinate Readout */}
      <div className="flex shrink-0 flex-wrap items-center justify-between gap-2 border-t border-bim-line bg-bim-surfaceAlt px-3 py-1.5 text-[11px] text-bim-ink2">
        <div>
          {matchedIndexEntry ? (
            <>
              🧱 <b>{matchedIndexEntry.ifcType}</b> · Revit <code>#{matchedIndexEntry.revitElementId ?? matchedIndexEntry.expressId}</code>
              {matchedIndexEntry.name ? ` · ${matchedIndexEntry.name}` : ""}
            </>
          ) : (
            <span>
              {isTH ? "คลิกชิ้นงานบน 3D หรือหมุด Issue เพื่อตรวจสอบ Element" : "Click any 3D mesh or Issue pin to inspect"}
            </span>
          )}
        </div>
        <div className="font-mono text-[10.5px]">
          {selectedIssue?.pinMetersX != null
            ? `BIM Z-Up (${selectedIssue.pinMetersX.toFixed(2)}, ${(selectedIssue.pinMetersY ?? 0).toFixed(2)}, ${(selectedIssue.pinMetersZ ?? 0).toFixed(2)}m) · `
            : ""}
          Navisworks: Mid/Right-Drag=Pan · Shift+Mid/Right-Drag=Orbit · Right-Click=Menu · Wheel=Zoom · Dbl-Mid/Home=Fit · WASD/QE=Walk
        </div>
      </div>
    </section>
  );
}
