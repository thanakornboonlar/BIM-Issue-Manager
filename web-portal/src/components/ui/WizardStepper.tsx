"use client";

import { RichTooltip } from "@/components/ui/RichTooltip";
import React from "react";
import { Check, Lock } from "lucide-react";

export type WizardStepperState = "done" | "active" | "upcoming" | "locked";

export interface WizardStepperItem {
  id: number;
  title: string;
  subtitle: string;
  icon: React.ReactNode;
  state: WizardStepperState;
}

interface WizardStepperProps {
  lang: "th" | "en";
  steps: readonly WizardStepperItem[];
  onSelectStep: (id: number) => void;
  className?: string;
}

export function WizardStepper({ lang, steps, onSelectStep, className = "" }: WizardStepperProps) {
  const isTH = lang === "th";
  return (
    <div
      className={`isolate rounded-xl border border-bim-line bg-bim-surface px-3 py-4 shadow-sm ${className}`.trim()}
    >
      <div className="grid grid-cols-2 gap-y-4 sm:grid-cols-4 sm:gap-y-0">
        {steps.map((step, idx) => {
          const isActive = step.state === "active";
          const isDone = step.state === "done";
          const isLocked = step.state === "locked";
          const isLit = isActive || isDone;

          return (
            <RichTooltip layout="contents" key={step.id} title={step.title}
              description={step.subtitle}
              hint={isLocked ? (isTH ? "ทำขั้นก่อนหน้าให้เสร็จเพื่อปลดล็อก" : "Complete the preceding step to unlock this one.") : (isTH ? "กด Enter เพื่อเปิดขั้นนี้" : "Press Enter to open this step.")}>
              <button
                type="button"
                onClick={() => onSelectStep(step.id)}
                aria-current={isActive ? "step" : undefined}
                aria-disabled={isLocked}
                className={`group relative flex flex-col items-center px-2 text-center focus-visible:outline-none ${
                  isLocked ? "cursor-not-allowed" : "cursor-pointer"
                }`}
              >
                {idx > 0 && (
                  <span
                    aria-hidden="true"
                    className={`pointer-events-none absolute left-[calc(-50%+26px)] right-[calc(50%+26px)] top-[23px] z-0 hidden h-[3px] rounded-full transition-colors duration-200 sm:block ${
                      isLit
                        ? "bg-[linear-gradient(95deg,#38BDF8_0%,#0369A1_60%,#0F172A_100%)]"
                        : "bg-bim-line"
                    }`}
                  />
                )}

                <span
                  className={`relative z-10 inline-flex h-12 w-12 items-center justify-center rounded-full transition-all duration-150 group-focus-visible:ring-2 group-focus-visible:ring-bim-brand/40 ${
                    !isLocked ? "group-hover:-translate-y-0.5" : ""
                  } ${
                    isActive
                      ? "bg-[linear-gradient(136deg,#38BDF8_0%,#0369A1_55%,#0F172A_100%)] text-white shadow-[0_0_0_4px_#E0F2FE,0_6px_16px_rgba(3,105,161,0.32)]"
                      : isDone
                        ? "bg-[linear-gradient(136deg,#38BDF8_0%,#0369A1_55%,#0F172A_100%)] text-white shadow-[0_4px_12px_rgba(3,105,161,0.24)]"
                        : isLocked
                          ? "bg-slate-300 text-white"
                          : "bg-slate-300 text-white group-hover:bg-bim-brand"
                  }`}
                >
                  {step.icon}
                  {isDone && (
                    <span className="absolute -bottom-0.5 -right-0.5 inline-flex h-[18px] w-[18px] items-center justify-center rounded-full border-2 border-white bg-bim-success text-white">
                      <Check className="h-2.5 w-2.5" strokeWidth={3} />
                    </span>
                  )}
                  {isLocked && (
                    <span className="absolute -bottom-0.5 -right-0.5 inline-flex h-[18px] w-[18px] items-center justify-center rounded-full border-2 border-white bg-white text-bim-ink3">
                      <Lock className="h-2.5 w-2.5" strokeWidth={2.4} />
                    </span>
                  )}
                </span>

                <span
                  className={`mt-2.5 text-xs leading-snug ${
                    isActive
                      ? "font-bold text-bim-ink"
                      : isDone
                        ? "font-bold text-bim-ink2"
                        : "font-semibold text-bim-ink3"
                  }`}
                >
                  {step.title}
                </span>
                <span className="mt-0.5 text-[10.5px] leading-snug text-bim-ink3">
                  {step.subtitle}
                </span>
              </button>
            </RichTooltip>
          );
        })}
      </div>
    </div>
  );
}
