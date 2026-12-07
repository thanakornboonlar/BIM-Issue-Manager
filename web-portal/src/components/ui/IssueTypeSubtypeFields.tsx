"use client";

import { useId } from "react";
import { Tag } from "lucide-react";
import { PresetComboBox } from "@/components/ui/PresetComboBox";
import { ISSUE_TYPE_PRESETS, getIssueSubtypePresets } from "@/lib/issue-presets";

export interface IssueTypeSubtypeFieldsProps {
  lang: "th" | "en";
  issueType: string;
  issueSubtype: string;
  onIssueTypeChange: (next: string) => void;
  onIssueSubtypeChange: (next: string) => void;
  showTagIcon?: boolean;
  labelClassName?: string;
}

export function IssueTypeSubtypeFields({
  lang,
  issueType,
  issueSubtype,
  onIssueTypeChange,
  onIssueSubtypeChange,
  showTagIcon = false,
  labelClassName = "grid gap-1 text-xs font-medium text-bim-ink2",
}: IssueTypeSubtypeFieldsProps) {
  const th = lang === "th";
  const typeId = useId();
  const subtypeId = useId();

  return (
    <>
      <div className={labelClassName}>
        <label htmlFor={typeId} className="inline-flex items-center gap-1">
          {showTagIcon && <Tag className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />}
          <span>{th ? "ประเภทประเด็น (Type)" : "Issue type"}</span>
        </label>
        <PresetComboBox
          id={typeId}
          lang={lang}
          value={issueType}
          onChange={onIssueTypeChange}
          options={ISSUE_TYPE_PRESETS}
          placeholder={th ? "เลือกหรือพิมพ์ประเภท..." : "Select or type issue type..."}
          ariaLabel={th ? "ประเภทประเด็น" : "Issue type"}
          toggleAriaLabel={th ? "เปิดรายการประเภทประเด็น" : "Toggle issue type options"}
          tooltipTitle={th ? "เลือกประเภทประเด็น (Type)" : "Select Issue Type"}
          tooltipDescription={
            th
              ? "เลือกประเภทมาตรฐาน (Coordination, Clash, Design, Quality, Safety) หรือพิมพ์เอง"
              : "Pick a standard type (Coordination, Clash, Design, Quality, Safety) or type custom text."
          }
          tooltipHint={
            th
              ? "ประเภทย่อยจะปรับตามประเภทที่เลือกอัตโนมัติ"
              : "Subtype options update dynamically from Issue Type."
          }
        />
      </div>

      <div className={labelClassName}>
        <label htmlFor={subtypeId} className="inline-flex items-center gap-1">
          {showTagIcon && <Tag className="h-3.5 w-3.5 text-bim-ink3" aria-hidden />}
          <span>{th ? "ประเภทย่อย (Subtype)" : "Subtype"}</span>
        </label>
        <PresetComboBox
          id={subtypeId}
          lang={lang}
          value={issueSubtype}
          onChange={onIssueSubtypeChange}
          options={getIssueSubtypePresets(issueType)}
          placeholder={th ? "เลือกหรือพิมพ์ประเภทย่อย..." : "Select or type subtype..."}
          ariaLabel={th ? "ประเภทย่อย" : "Issue subtype"}
          toggleAriaLabel={th ? "เปิดรายการประเภทย่อย" : "Toggle issue subtype options"}
          tooltipTitle={th ? "เลือกประเภทย่อย (Subtype)" : "Select Issue Subtype"}
          tooltipDescription={
            th
              ? "เลือกรายการย่อยตามประเภทที่เลือก (เช่น Hard Clash, Clearance, Duplicate) หรือพิมพ์เอง"
              : "Pick a subtype matching the chosen Issue Type (e.g. Hard Clash, Clearance, Duplicate) or enter custom text."
          }
          tooltipHint={th ? "เลือกแถวแรกเพื่อล้างค่าได้ทันที" : "Choose the first row to clear Subtype."}
        />
      </div>
    </>
  );
}
