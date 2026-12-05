"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React, { useLayoutEffect, useRef, useState } from "react";
import {
  Camera,
  Copy,
  Crosshair,
  Eye,
  FileText,
  Images,
  Link2,
  Lock,
  Scissors,
  Video,
} from "lucide-react";
import { formatElementIdsForRevit } from "@/lib/element-refs";
import { ALL_ISSUE_STATUSES } from "@/lib/issue-permissions";
import { ISSUE_STATUS_THEME } from "@/lib/status-theme";
import type { BimIssueModel, IssueStatus } from "@/lib/types";
import { StatusBadge } from "./StatusBadge";

interface IssueCardContextMenuProps {
  issue: BimIssueModel;
  x: number;
  y: number;
  lang: "th" | "en";
  canChangeStatus: boolean;
  canAttachReply: boolean;
  isReadOnly: boolean;
  roleLabel: string;
  onClose: () => void;
  onFocus3D: () => void;
  onNavisCamera: () => void;
  onIsolateDim: () => void;
  onSectionBox3m: () => void;
  onChangeStatus: (status: IssueStatus) => void;
  onCopyRevitIds: (formattedIds: string) => void;
  onCopyIdTitle: () => void;
  onCopyIssueLink: () => void;
  onViewBeforeAfter: () => void;
  onCaptureAfter: () => void;
}

const COMPACT_STATUS_LABEL: Record<IssueStatus, string> = {
  Open: "Open",
  InProgress: "InProg",
  Pending: "Pending",
  InReview: "Review",
  Closed: "Closed",
};

export function IssueCardContextMenu({
  issue,
  x,
  y,
  lang,
  canChangeStatus,
  canAttachReply,
  isReadOnly,
  roleLabel,
  onClose,
  onFocus3D,
  onNavisCamera,
  onIsolateDim,
  onSectionBox3m,
  onChangeStatus,
  onCopyRevitIds,
  onCopyIdTitle,
  onCopyIssueLink,
  onViewBeforeAfter,
  onCaptureAfter,
}: IssueCardContextMenuProps) {
  const isTH = lang === "th";
  const menuRef = useRef<HTMLDivElement | null>(null);
  const [pos, setPos] = useState<{ left: number; top: number }>({ left: x, top: y });

  useLayoutEffect(() => {
    const el = menuRef.current;
    if (!el || typeof window === "undefined") return;
    const rect = el.getBoundingClientRect();
    const pad = 12;
    const maxLeft = Math.max(pad, window.innerWidth - rect.width - pad);
    const maxTop = Math.max(pad, window.innerHeight - rect.height - pad);
    setPos({
      left: Math.min(Math.max(pad, x), maxLeft),
      top: Math.min(Math.max(pad, y), maxTop),
    });
  }, [x, y, issue.id]);

  useLayoutEffect(() => {
    const handlePointerDown = (ev: MouseEvent) => {
      if (!menuRef.current) return;
      if (!menuRef.current.contains(ev.target as Node)) {
        onClose();
      }
    };
    const handleKeyDown = (ev: KeyboardEvent) => {
      if (ev.key === "Escape") {
        ev.preventDefault();
        onClose();
      }
    };
    const handleDismiss = () => onClose();

    window.addEventListener("mousedown", handlePointerDown, true);
    window.addEventListener("keydown", handleKeyDown);
    window.addEventListener("scroll", handleDismiss, true);
    window.addEventListener("resize", handleDismiss);
    return () => {
      window.removeEventListener("mousedown", handlePointerDown, true);
      window.removeEventListener("keydown", handleKeyDown);
      window.removeEventListener("scroll", handleDismiss, true);
      window.removeEventListener("resize", handleDismiss);
    };
  }, [onClose]);

  const hasPin = issue.pinMetersX != null && issue.pinMetersY != null;
  const hasCameraPose = Boolean(issue.cameraPose);
  const hasElements = issue.elementRefs.length > 0;
  const canSection = hasPin || hasElements;
  const formattedRevitIds = formatElementIdsForRevit(issue.elementRefs.map((r) => r.elementId));
  const revitIdCount = formattedRevitIds ? formattedRevitIds.split(",").length : 0;
  const imageCount = issue.images.filter((img) => Boolean(img.dataUrl || img.mediaUrl)).length;
  const canCaptureAfter = canAttachReply && !isReadOnly;

  const menuItemClass = (disabled: boolean) =>
    `flex w-full items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-left text-[12px] font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
      disabled
        ? "cursor-not-allowed opacity-45 text-bim-ink3"
        : "cursor-pointer text-bim-ink hover:bg-bim-surfaceAlt active:bg-bim-brandSoft/50"
    }`;

  return (
    <div
      ref={menuRef}
      role="menu"
      aria-label={isTH ? `เมนูจัดการประเด็น ${issue.displayId}` : `Issue actions for ${issue.displayId}`}
      onContextMenu={(e) => e.preventDefault()}
      style={{ left: `${pos.left}px`, top: `${pos.top}px` }}
      className="fixed z-50 w-[292px] rounded-xl border border-bim-lineStrong/90 bg-white/95 p-1.5 shadow-xl ring-1 ring-slate-900/5 backdrop-blur-md"
    >
      {/* Header */}
      <div className="mb-1 border-b border-bim-line px-2 pb-1.5 pt-1">
        <div className="flex items-center justify-between gap-2">
          <span className="font-mono text-[11px] font-bold tabular-nums text-bim-brandDark">
            {issue.displayId || issue.id.slice(0, 8)}
          </span>
          <StatusBadge status={issue.status} showDot />
        </div>
        <div className="mt-0.5 truncate text-[11px] font-semibold text-bim-ink2" title={issue.title}>
          {issue.title}
        </div>
      </div>

      {/* Group 1: 3D Navigation */}
      <div className="px-2 pb-0.5 pt-1 text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
        {isTH ? "นำทางใน 3D" : "3D Navigation"}
      </div>
      <div className="flex flex-col gap-0.5">
        <RichTooltip layout="contents" title={isTH ? "โฟกัสประเด็น" : "Focus issue"}
          description={isTH ? "เลื่อนกล้อง 3D ไปยังประเด็นที่เลือก" : "Move the 3D camera to the selected issue."}
          hint={isTH ? "คีย์ลัด F" : "Shortcut: F."}>
          <button
            type="button"
            role="menuitem"
            disabled={!hasPin}
            onClick={() => {
              if (!hasPin) return;
              onFocus3D();
              onClose();
            }}
            className={menuItemClass(!hasPin)}
          >
            <span className="flex items-center gap-2">
              <Crosshair className="h-3.5 w-3.5 text-bim-brand" strokeWidth={2} />
              <span>{isTH ? "Focus ใน 3D" : "Focus in 3D"}</span>
            </span>
            <kbd className="rounded border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] font-semibold text-bim-ink3">
              F
            </kbd>
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "มุมกล้อง Navisworks" : "Navisworks camera"}
          description={isTH ? "ใช้มุมกล้องที่บันทึกมากับประเด็น" : "Use the camera saved with the issue."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            disabled={!hasCameraPose}
            onClick={() => {
              if (!hasCameraPose) return;
              onNavisCamera();
              onClose();
            }}
            className={menuItemClass(!hasCameraPose)}
          >
            <span className="flex items-center gap-2">
              <Video className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "มุมกล้อง Navisworks" : "Navisworks Camera"}</span>
            </span>
            {!hasCameraPose && (
              <span className="text-[9.5px] text-bim-ink3">{isTH ? "ไม่มีข้อมูล" : "None"}</span>
            )}
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "แยกชิ้นงานของประเด็น" : "Isolate issue elements"}
          description={isTH ? "แยกดูชิ้นงานของประเด็นในมุมมอง 3D" : "Inspect the issue elements separately in 3D."}
          hint={isTH ? "คีย์ลัด I" : "Shortcut: I."}>
          <button
            type="button"
            role="menuitem"
            disabled={!hasElements}
            onClick={() => {
              if (!hasElements) return;
              onIsolateDim();
              onClose();
            }}
            className={menuItemClass(!hasElements)}
          >
            <span className="flex items-center gap-2">
              <Eye className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "Isolate ชิ้นงาน (Dim)" : "Isolate Elements (Dim)"}</span>
            </span>
            <kbd className="rounded border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] font-semibold text-bim-ink3">
              I
            </kbd>
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "กล่องตัด" : "Section Box"}
          description={isTH ? "ตัดโมเดลรอบตำแหน่งประเด็นในระยะ 3 เมตร" : "Clip the model within 3 m of the issue."}
          hint={isTH ? "คีย์ลัด B" : "Shortcut: B."}>
          <button
            type="button"
            role="menuitem"
            disabled={!canSection}
            onClick={() => {
              if (!canSection) return;
              onSectionBox3m();
              onClose();
            }}
            className={menuItemClass(!canSection)}
          >
            <span className="flex items-center gap-2">
              <Scissors className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "ตัด Section Box (±3m)" : "Section Box (±3m)"}</span>
            </span>
            <kbd className="rounded border border-bim-line bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] font-semibold text-bim-ink3">
              B
            </kbd>
          </button>
        </RichTooltip>
      </div>

      <div className="my-1.5 border-t border-bim-line" />

      {/* Group 2: Quick Status */}
      <div className="flex items-center justify-between gap-2 px-2 pb-1">
        <span className="text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
          {isTH ? "เปลี่ยนสถานะด่วน" : "Quick Status"}
        </span>
        {!canChangeStatus && (
          <span className="inline-flex items-center gap-1 rounded-full bg-bim-neutralSoft px-1.5 py-0.5 text-[9px] font-semibold text-bim-ink3">
            <Lock className="h-2.5 w-2.5" strokeWidth={2} />
            <span>{roleLabel}</span>
          </span>
        )}
      </div>
      <div className="grid grid-cols-5 gap-1 px-1 pb-1">
        {ALL_ISSUE_STATUSES.map((st) => {
          const isCur = issue.status === st;
          const theme = ISSUE_STATUS_THEME[st];
          return (
            <RichTooltip layout="contents" key={st} title={st}
              description={isTH ? "เปลี่ยนประเด็นนี้เป็นสถานะที่เลือก" : "Change this issue to the selected status."} hint={isTH ? "รายละเอียดอื่นของประเด็นจะคงอยู่" : "The issue retains its other details."}>
              <button
                type="button"
                role="menuitemradio"
                aria-checked={isCur}
                aria-label={st}
                disabled={!canChangeStatus}
                onClick={() => {
                  if (!canChangeStatus) return;
                  onChangeStatus(st);
                  onClose();
                }}
                className={`flex flex-col items-center justify-center gap-0.5 rounded-md border px-1 py-1 text-[9.5px] font-bold transition-all focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-bim-brand/40 ${
                  isCur
                    ? `${theme.actionActiveClass} ring-2 ring-bim-brand/25`
                    : `border-bim-line bg-white text-bim-ink2 ${
                        canChangeStatus ? `${theme.actionHoverClass} cursor-pointer` : "cursor-not-allowed opacity-45"
                      }`
                }`}
              >
                <span
                  className={`h-1.5 w-1.5 rounded-full ${isCur ? "bg-white" : theme.dotClass}`}
                />
                <span className="truncate">{COMPACT_STATUS_LABEL[st]}</span>
              </button>
            </RichTooltip>
          );
        })}
      </div>

      <div className="my-1.5 border-t border-bim-line" />

      {/* Group 3: Copy for Revit / Chat */}
      <div className="px-2 pb-0.5 text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
        {isTH ? "คัดลอกสำหรับ Revit / แชท" : "Copy for Revit / Chat"}
      </div>
      <div className="flex flex-col gap-0.5">
        <RichTooltip layout="contents" title={isTH ? "คัดลอก Revit IDs" : "Copy Revit IDs"}
          description={isTH ? "คัดลอกรหัสชิ้นงานของประเด็นนี้เพื่อใช้ใน Revit" : "Copy this issue’s element identifiers for use in Revit."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            disabled={!formattedRevitIds}
            onClick={() => {
              if (!formattedRevitIds) return;
              onCopyRevitIds(formattedRevitIds);
              onClose();
            }}
            className={menuItemClass(!formattedRevitIds)}
          >
            <span className="flex items-center gap-2">
              <Copy className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "คัดลอก Revit IDs" : "Copy Revit IDs"}</span>
            </span>
            <span className="max-w-[92px] truncate rounded bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] font-semibold tabular-nums text-bim-ink3">
              {revitIdCount === 0
                ? isTH
                  ? "ไม่มี"
                  : "None"
                : revitIdCount === 1
                  ? `#${formattedRevitIds}`
                  : `${revitIdCount} IDs`}
            </span>
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "คัดลอกข้อมูลประเด็น" : "Copy issue information"}
          description={isTH ? "คัดลอกสรุปประเด็นเป็นข้อความ" : "Copy the issue summary as text."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              onCopyIdTitle();
              onClose();
            }}
            className={menuItemClass(false)}
          >
            <span className="flex items-center gap-2">
              <FileText className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "คัดลอกรหัส + หัวข้อ" : "Copy ID + Title"}</span>
            </span>
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "คัดลอกลิงก์ประเด็น" : "Copy issue link"}
          description={isTH ? "คัดลอกลิงก์ตรงของประเด็นนี้" : "Copy a direct link to this issue."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              onCopyIssueLink();
              onClose();
            }}
            className={menuItemClass(false)}
          >
            <span className="flex items-center gap-2">
              <Link2 className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "คัดลอกลิงก์ Issue นี้" : "Copy Issue Link"}</span>
            </span>
          </button>
        </RichTooltip>
      </div>

      <div className="my-1.5 border-t border-bim-line" />

      {/* Group 4: Snapshots & Media */}
      <div className="px-2 pb-0.5 text-[10px] font-bold uppercase tracking-wider text-bim-ink3">
        {isTH ? "ภาพประกอบ" : "Snapshots & Media"}
      </div>
      <div className="flex flex-col gap-0.5">
        <RichTooltip layout="contents" title={isTH ? "ดูภาพ Before / After" : "View Before / After"}
          description={isTH ? "เปิดภาพก่อนและหลังแก้ของประเด็นนี้" : "Open the issue’s Before and After snapshots."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            disabled={imageCount === 0}
            onClick={() => {
              if (imageCount === 0) return;
              onViewBeforeAfter();
              onClose();
            }}
            className={menuItemClass(imageCount === 0)}
          >
            <span className="flex items-center gap-2">
              <Images className="h-3.5 w-3.5 text-bim-ink2" strokeWidth={2} />
              <span>{isTH ? "ดูภาพ Before / After" : "View Before / After"}</span>
            </span>
            <span className="rounded bg-bim-surfaceAlt px-1.5 py-0.5 font-mono text-[9.5px] font-semibold tabular-nums text-bim-ink3">
              {imageCount}
            </span>
          </button>
        </RichTooltip>

        <RichTooltip layout="contents" title={isTH ? "บันทึกภาพ After" : "Capture After image"}
          description={isTH ? "บันทึกมุมมอง 3D ปัจจุบันเป็นภาพหลังแก้" : "Capture the current 3D view as the After snapshot."}
          hint={isTH ? "กด Enter เมื่อโฟกัสปุ่ม" : "Press Enter when the button is focused."}>
          <button
            type="button"
            role="menuitem"
            disabled={!canCaptureAfter}
            onClick={() => {
              if (!canCaptureAfter) return;
              onCaptureAfter();
              onClose();
            }}
            className={menuItemClass(!canCaptureAfter)}
          >
            <span className="flex items-center gap-2">
              <Camera className="h-3.5 w-3.5 text-bim-brand" strokeWidth={2} />
              <span>{isTH ? "แคป 3D เป็นภาพ After" : "Capture 3D as After"}</span>
            </span>
            {!canCaptureAfter && (
              <Lock className="h-3 w-3 text-bim-ink3" strokeWidth={2} />
            )}
          </button>
        </RichTooltip>
      </div>
    </div>
  );
}
