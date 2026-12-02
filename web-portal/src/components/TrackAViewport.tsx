"use client";

import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
import JSZip from "jszip";
import { bimMetersToThree, DEFAULT_ORIGIN_OFFSET } from "@/lib/coord-3d";
import { clearOldFragVersions, computeSha256Hex, getCachedFrag, putCachedFrag } from "@/lib/frag-cache";
import type {
  BimIssueModel,
  FederatedModelEntry,
  IfcElementIndexEntry,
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
  onChangeOriginOffset: (next: OriginOffset) => void;
  onRegisterModel: (model: FederatedModelEntry, indexEntries: IfcElementIndexEntry[]) => void;
  onToggleModelVisible: (modelId: string) => void;
  onSelectIssue: (issueId: string) => void;
  onCaptureAfter: (dataUrl: string) => void;
  onUpdateElementIndex?: (entries: IfcElementIndexEntry[]) => void;
}

interface ScreenPin {
  issue: BimIssueModel;
  x: number;
  y: number;
  visible: boolean;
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
  onChangeOriginOffset,
  onRegisterModel,
  onToggleModelVisible,
  onSelectIssue,
  onCaptureAfter,
}: TrackAViewportProps) {
  const isTH = lang === "th";
  const mountRef = useRef<HTMLDivElement | null>(null);
  const rendererRef = useRef<THREE.WebGLRenderer | null>(null);
  const sceneRef = useRef<THREE.Scene | null>(null);
  const cameraRef = useRef<THREE.PerspectiveCamera | null>(null);
  const controlsRef = useRef<OrbitControls | null>(null);
  const modelsRootRef = useRef<THREE.Group | null>(null);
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
  const [navPreset, setNavPreset] = useState<"revit_cad" | "sketchup">("revit_cad");
  const [activeTool, setActiveTool] = useState<"select" | "orbit" | "pan" | "measure">("select");
  const [measurePts, setMeasurePts] = useState<THREE.Vector3[]>([]);
  const [measureDistM, setMeasureDistM] = useState<number | null>(null);
  const [pickedElement, setPickedElement] = useState<IfcElementIndexEntry | null>(null);
  const [elementIndex, setElementIndex] = useState<IfcElementIndexEntry[]>([]);
  const [loadingMsg, setLoadingMsg] = useState("");
  const [screenPins, setScreenPins] = useState<ScreenPin[]>([]);
  const [showOriginCalib, setShowOriginCalib] = useState(false);

  const issuesRef = useRef(issues);
  issuesRef.current = issues;
  const originRef = useRef(originOffset);
  originRef.current = originOffset;
  const navPresetRef = useRef(navPreset);
  navPresetRef.current = navPreset;
  const activeToolRef = useRef(activeTool);
  activeToolRef.current = activeTool;
  const lastMiddleDownRef = useRef<number>(0);
  const leftDownPosRef = useRef<{ x: number; y: number } | null>(null);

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

  const handleZoomExtents = useCallback(() => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    const modelsRoot = modelsRootRef.current;
    if (!cam || !ctrl || !modelsRoot) return;

    const box = new THREE.Box3();
    modelsRoot.traverse((obj) => {
      if (obj instanceof THREE.Mesh && obj.visible) {
        box.expandByObject(obj);
      }
    });

    if (box.isEmpty()) {
      ctrl.target.set(11, 2.0, -8);
      cam.position.set(24, 16, 12);
      ctrl.update();
      return;
    }

    const center = new THREE.Vector3();
    const size = new THREE.Vector3();
    box.getCenter(center);
    box.getSize(size);
    const dist = Math.max(size.x, size.y, size.z, 8) * 1.15;
    ctrl.target.copy(center);
    cam.position.copy(center).add(new THREE.Vector3(dist * 0.85, dist * 0.6, dist * 0.85));
    ctrl.update();
  }, []);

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
      const p3 = bimMetersToThree(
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
  }, []);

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
      RIGHT: THREE.MOUSE.ROTATE,
    };
    controls.target.set(11, 2.0, -8);
    controls.update();
    controlsRef.current = controls;

    const dom = renderer.domElement;

    const onPointerDownCapture = (e: PointerEvent) => {
      if (e.button === 0) {
        leftDownPosRef.current = { x: e.clientX, y: e.clientY };
        if (activeToolRef.current === "orbit") {
          const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
          if (hit) controls.target.copy(hit.point);
        }
        return;
      }

      if (e.button === 1) {
        e.preventDefault();
        const now = performance.now();
        if (now - lastMiddleDownRef.current < 320) {
          lastMiddleDownRef.current = 0;
          e.stopPropagation();
          if (navPresetRef.current === "revit_cad") {
            handleZoomExtents();
          } else {
            const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
            if (hit) {
              const offset = camera.position.clone().sub(controls.target);
              controls.target.copy(hit.point);
              camera.position.copy(hit.point).add(offset);
              controls.update();
            } else {
              handleZoomExtents();
            }
          }
          return;
        }
        lastMiddleDownRef.current = now;

        const middleRotate =
          navPresetRef.current === "revit_cad" ? e.shiftKey : !e.shiftKey;
        controls.mouseButtons.MIDDLE = middleRotate
          ? THREE.MOUSE.ROTATE
          : THREE.MOUSE.PAN;
        if (middleRotate) {
          const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
          if (hit) controls.target.copy(hit.point);
        }
        return;
      }

      if (e.button === 2) {
        if (navPresetRef.current === "revit_cad") {
          const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
          if (hit) controls.target.copy(hit.point);
        }
      }
    };

    const onMouseDownBlockMiddle = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    const onAuxClick = (e: MouseEvent) => {
      if (e.button === 1) e.preventDefault();
    };
    const onContextMenu = (e: MouseEvent) => {
      e.preventDefault();
    };

    dom.addEventListener("pointerdown", onPointerDownCapture, { capture: true });
    dom.addEventListener("mousedown", onMouseDownBlockMiddle);
    dom.addEventListener("auxclick", onAuxClick);
    dom.addEventListener("contextmenu", onContextMenu);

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

    const animate = () => {
      animRef.current = requestAnimationFrame(animate);
      controls.update();
      renderer.render(scene, camera);
      projectPinsToScreen();
    };
    animate();

    return () => {
      cancelAnimationFrame(animRef.current);
      resizeObserver.disconnect();
      dom.removeEventListener("pointerdown", onPointerDownCapture, { capture: true });
      dom.removeEventListener("mousedown", onMouseDownBlockMiddle);
      dom.removeEventListener("auxclick", onAuxClick);
      dom.removeEventListener("contextmenu", onContextMenu);
      controls.dispose();
      renderer.dispose();
      if (renderer.domElement.parentNode === container) {
        container.removeChild(renderer.domElement);
      }
    };
  }, [projectPinsToScreen, raycastSurfaceAtClient, handleZoomExtents]);

  // Sync mouse button mapping with selected Nav Preset + Left-click Tool
  useEffect(() => {
    const ctrl = controlsRef.current;
    if (!ctrl) return;
    ctrl.mouseButtons = {
      LEFT:
        activeTool === "orbit"
          ? THREE.MOUSE.ROTATE
          : activeTool === "pan"
            ? THREE.MOUSE.PAN
            : null,
      MIDDLE: navPreset === "revit_cad" ? THREE.MOUSE.PAN : THREE.MOUSE.ROTATE,
      RIGHT: navPreset === "revit_cad" ? THREE.MOUSE.ROTATE : THREE.MOUSE.PAN,
    };
  }, [navPreset, activeTool]);

  // SketchUp / Revit keyboard shortcuts (Space, O, H, T, Shift+Z, Escape)
  useEffect(() => {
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

      if (e.code === "Space") {
        e.preventDefault();
        setActiveTool("select");
        return;
      }

      const keyLower = e.key.toLowerCase();
      if (e.shiftKey && keyLower === "z") {
        e.preventDefault();
        handleZoomExtents();
        return;
      }
      if (!e.ctrlKey && !e.metaKey && !e.altKey) {
        if (keyLower === "o") {
          setActiveTool("orbit");
          return;
        }
        if (keyLower === "h") {
          setActiveTool("pan");
          return;
        }
        if (keyLower === "t") {
          setActiveTool("measure");
          return;
        }
      }
      if (e.key === "Escape") {
        if (measureGroupRef.current) measureGroupRef.current.clear();
        setMeasurePts([]);
        setMeasureDistM(null);
        setIsolateOn(false);
        setActiveTool("select");
      }
    };

    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [handleZoomExtents]);

  // Sync Layer Visibility, Isolate/X-Ray, and 6-Plane Section Box
  useEffect(() => {
    const modelsRoot = modelsRootRef.current;
    const scene = sceneRef.current;
    const renderer = rendererRef.current;
    if (!modelsRoot || !scene || !renderer) return;

    const modelVis = new Map(federatedModels.map((m) => [m.id, m.visible]));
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

      if (selectedIssue?.pinMetersX != null && selectedIssue?.pinMetersY != null) {
        const p3 = bimMetersToThree(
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
      obj.visible = discOk && modOk;

      const origMat = ud.origMaterial;
      if (!origMat) return;

      const isTarget =
        (pickedElement && pickedElement.expressId === ud.expressId && pickedElement.modelId === ud.modelId) ||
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
      } else {
        if (origMat instanceof THREE.MeshStandardMaterial || origMat instanceof THREE.MeshLambertMaterial) {
          origMat.clippingPlanes = activePlanes;
          origMat.needsUpdate = true;
        }
        obj.material = origMat;
      }
    });
  }, [activeDisciplines, federatedModels, sectionBoxOn, isolateOn, selectedIssue, pickedElement, originOffset, activeRoomCutId, selectedRoom]);

  // Helper: Focus Camera on Selected Issue or Preset
  const flyToPoint = (target: THREE.Vector3, offset: THREE.Vector3) => {
    const cam = cameraRef.current;
    const ctrl = controlsRef.current;
    if (!cam || !ctrl) return;
    ctrl.target.copy(target);
    cam.position.copy(target).add(offset);
    ctrl.update();
  };

  const handleFocusIssue = () => {
    if (!selectedIssue || selectedIssue.pinMetersX == null || selectedIssue.pinMetersY == null) return;
    const p3 = bimMetersToThree(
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
  const mountParsedIfc = async (modelId: string, modelName: string, fileHash: string, buffer: ArrayBuffer) => {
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

    const modelGroup = new THREE.Group();
    modelGroup.name = modelId;
    const extractedIndex: IfcElementIndexEntry[] = [];
    const seenExpressIds = new Set<number>();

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
              ifcTypeName = String((line.type as string | number) ?? "IfcProduct");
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
          const verts = ifcApi.GetVertexArray(geom.GetVertexData(), geom.GetVertexDataSize());
          const indices = ifcApi.GetIndexArray(geom.GetIndexData(), geom.GetIndexDataSize());

          const numVerts = Math.floor(verts.length / 6);
          const pos = new Float32Array(numVerts * 3);
          const norm = new Float32Array(numVerts * 3);
          for (let v = 0; v < numVerts; v++) {
            pos[v * 3] = verts[v * 6];
            pos[v * 3 + 1] = verts[v * 6 + 1];
            pos[v * 3 + 2] = verts[v * 6 + 2];
            norm[v * 3] = verts[v * 6 + 3];
            norm[v * 3 + 1] = verts[v * 6 + 4];
            norm[v * 3 + 2] = verts[v * 6 + 5];
          }

          const bufGeom = new THREE.BufferGeometry();
          bufGeom.setAttribute("position", new THREE.BufferAttribute(pos, 3));
          bufGeom.setAttribute("normal", new THREE.BufferAttribute(norm, 3));
          bufGeom.setIndex(new THREE.BufferAttribute(indices, 1));

          const col = placed.color;
          const mat = new THREE.MeshStandardMaterial({
            color: new THREE.Color(col.x, col.y, col.z),
            transparent: col.w < 0.99,
            opacity: col.w,
            roughness: 0.65,
            side: THREE.DoubleSide,
          });

          const mesh = new THREE.Mesh(bufGeom, mat);
          mesh.applyMatrix4(new THREE.Matrix4().fromArray(placed.flatTransformation));
          mesh.userData = {
            modelId,
            discipline,
            expressId: expId,
            revitElementId: revitTag,
            ifcType: ifcTypeName,
            name: elemName,
            origMaterial: mat,
          };
          modelGroup.add(mesh);
          geom.delete();
        }
        flatMesh.delete();
      },
      true
    );

    ifcApi.CloseModel(modelHandle);
    ifcApi.Dispose();

    // Remove demo placeholder once real federated IFC loads
    const demoGroup = modelsRoot.getObjectByName("model-demo-federated");
    if (demoGroup) {
      modelsRoot.remove(demoGroup);
    }
    modelsRoot.add(modelGroup);

    // Cache IFC payload in IndexedDB keyed by fileHash for instant repeat visits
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

    // Frame loaded model bounding box
    const box = new THREE.Box3().setFromObject(modelGroup);
    if (!box.isEmpty()) {
      const center = new THREE.Vector3();
      const size = new THREE.Vector3();
      box.getCenter(center);
      box.getSize(size);
      const dist = Math.max(size.x, size.y, size.z, 10) * 1.15;
      ctrl.target.copy(center);
      cam.position.copy(center).add(new THREE.Vector3(dist, dist * 0.7, dist));
      ctrl.update();
    }

    setElementIndex((prev) => [...prev.filter((e) => e.modelId !== "demo-federated"), ...extractedIndex]);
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
  };

  const handleUploadIfcOrFrag = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = "";
    if (!file) return;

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
      setLoadingMsg(err instanceof Error ? err.message : "Failed to load .ifc/.bimfrag");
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
    if (activeTool !== "select" && activeTool !== "measure") return;

    if (leftDownPosRef.current) {
      const moved = Math.hypot(
        e.clientX - leftDownPosRef.current.x,
        e.clientY - leftDownPosRef.current.y
      );
      if (moved > 5) return;
    }

    const hit = raycastSurfaceAtClient(e.clientX, e.clientY);
    if (!hit) return;

    if (activeTool === "measure" && measureGroupRef.current) {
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

    const ud = hit.object.userData as {
      expressId?: number;
      revitElementId?: string;
      ifcType?: string;
      name?: string;
      discipline?: string;
      modelId?: string;
    };
    if (ud.expressId != null) {
      setPickedElement({
        expressId: ud.expressId,
        revitElementId: ud.revitElementId || undefined,
        ifcType: ud.ifcType || "IfcProduct",
        name: ud.name || undefined,
        discipline: ud.discipline || "AR",
        modelId: ud.modelId || "demo-federated",
      });
    }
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
          {/* Navigation Mode Toggle: Revit/CAD vs SketchUp */}
          <div className="flex overflow-hidden rounded border border-bim-lineStrong bg-bim-surface">
            <button
              type="button"
              onClick={() => setNavPreset("revit_cad")}
              title={
                isTH
                  ? "Revit / CAD: ปุ่มกลาง=Pan · Shift+กลาง/ขวา=Orbit · ซ้าย=Select"
                  : "Revit / CAD: Middle=Pan · Shift+Mid/Right=Orbit · Left=Select"
              }
              className={`h-7 px-2 text-[10.5px] font-bold ${
                navPreset === "revit_cad"
                  ? "bg-bim-brandSoft text-bim-brandDark"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              🖱 Revit/CAD
            </button>
            <button
              type="button"
              onClick={() => setNavPreset("sketchup")}
              title={
                isTH
                  ? "SketchUp: ปุ่มกลาง=Orbit · Shift+กลาง/ขวา=Pan · ซ้าย=Select"
                  : "SketchUp: Middle=Orbit · Shift+Mid/Right=Pan · Left=Select"
              }
              className={`h-7 border-l border-bim-lineStrong px-2 text-[10.5px] font-bold ${
                navPreset === "sketchup"
                  ? "bg-bim-brandSoft text-bim-brandDark"
                  : "text-bim-ink2 hover:bg-bim-surfaceAlt"
              }`}
            >
              🖱 SketchUp
            </button>
          </div>

          {!isReadOnly && (
            <label className="inline-flex h-7 cursor-pointer items-center gap-1 rounded border border-bim-lineStrong bg-bim-surface px-2 text-[11px] font-semibold text-bim-ink hover:bg-bim-surfaceAlt">
              📦 {isTH ? "เปิดไฟล์ .ifc / .bimfrag" : "Load .ifc / .bimfrag"}
              <input type="file" accept=".ifc,.bimfrag,.zip" className="hidden" onChange={handleUploadIfcOrFrag} />
            </label>
          )}
          <button
            type="button"
            onClick={() => setSectionBoxOn(!sectionBoxOn)}
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              sectionBoxOn
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            ✂ Section ±3m
          </button>
          <button
            type="button"
            onClick={() => setIsolateOn(!isolateOn)}
            className={`h-7 rounded border px-2 text-[11px] font-semibold ${
              isolateOn
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong bg-bim-surface text-bim-ink2"
            }`}
          >
            🎯 Isolate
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

      {/* Discipline + Tool Shortcuts + Camera Strip */}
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
        </div>

        <div className="flex flex-wrap items-center gap-1">
          {/* Left-click Tool Selector with Keyboard Shortcuts */}
          <button
            type="button"
            onClick={() => setActiveTool("select")}
            title="Select Tool (Space)"
            className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
              activeTool === "select"
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong hover:bg-bim-surfaceAlt"
            }`}
          >
            🖱 Select (Space)
          </button>
          <button
            type="button"
            onClick={() => setActiveTool("orbit")}
            title="Orbit Tool (O)"
            className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
              activeTool === "orbit"
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong hover:bg-bim-surfaceAlt"
            }`}
          >
            🔄 Orbit (O)
          </button>
          <button
            type="button"
            onClick={() => setActiveTool("pan")}
            title="Pan Tool (H)"
            className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
              activeTool === "pan"
                ? "border-bim-brand bg-bim-brandSoft text-bim-brandDark"
                : "border-bim-lineStrong hover:bg-bim-surfaceAlt"
            }`}
          >
            ✋ Pan (H)
          </button>
          <button
            type="button"
            onClick={() => {
              const next = activeTool === "measure" ? "select" : "measure";
              setActiveTool(next);
              if (next === "select" && measureGroupRef.current) {
                measureGroupRef.current.clear();
                setMeasurePts([]);
                setMeasureDistM(null);
              }
            }}
            title="Tape Measure Tool (T)"
            className={`rounded border px-2 py-0.5 text-[10px] font-bold ${
              activeTool === "measure"
                ? "border-bim-warn bg-bim-warnSoft text-bim-warn"
                : "border-bim-lineStrong hover:bg-bim-surfaceAlt"
            }`}
          >
            📏 Measure (T)
          </button>
          <button
            type="button"
            onClick={handleZoomExtents}
            title="Zoom Extents (Shift+Z)"
            className="rounded border border-bim-lineStrong px-2 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt"
          >
            ⛶ Fit (Shift+Z)
          </button>
          <span className="mx-0.5 text-bim-lineStrong">|</span>
          <button type="button" onClick={() => handleCameraPreset("iso")} className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Iso
          </button>
          <button type="button" onClick={() => handleCameraPreset("top")} className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Top
          </button>
          <button type="button" onClick={() => handleCameraPreset("front")} className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            Front
          </button>
          <button type="button" onClick={handleFocusIssue} className="rounded border border-bim-brand bg-bim-brandSoft px-2 py-0.5 text-[10px] font-bold text-bim-brandDark">
            🎯 Focus
          </button>
          <button type="button" onClick={() => setShowOriginCalib(!showOriginCalib)} className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
            🧭 Origin
          </button>
          <button type="button" onClick={handleExportBimfrag} className="rounded border border-bim-lineStrong px-1.5 py-0.5 text-[10px] font-semibold hover:bg-bim-surfaceAlt">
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

      {/* WebGL2 Canvas + Synchronized 3D Issue Pushpin Overlay */}
      <div className="relative min-h-[280px] flex-1 overflow-hidden">
        <div
          ref={mountRef}
          onClick={handleCanvasClick}
          className={`h-full w-full ${
            activeTool === "measure"
              ? "cursor-crosshair"
              : activeTool === "orbit" || activeTool === "pan"
                ? "cursor-grab active:cursor-grabbing"
                : "cursor-default"
          }`}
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
          {navPreset === "revit_cad"
            ? "Revit/CAD: Mid=Pan · Shift+Mid/Right=Orbit · Dbl-Mid=Fit"
            : "SketchUp: Mid=Orbit · Shift+Mid/Right=Pan · Dbl-Mid=Center"}
        </div>
      </div>
    </section>
  );
}
