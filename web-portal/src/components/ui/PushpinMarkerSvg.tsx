"use client";

import {
  getPushpinScale,
  type PushpinShapeStyle,
  type PushpinSizePreset,
} from "@/lib/pin-settings";

export interface PushpinMarkerSvgProps {
  shape: PushpinShapeStyle;
  color: string;
  label: string;
  size?: PushpinSizePreset;
  selected?: boolean;
  showCrosshair?: boolean;
  basePx?: number;
  className?: string;
}

/**
 * Vector 3D Pushpin SVG matching Desktop Navisworks / Revit shapes (`Lollipop`, `Teardrop`,
 * `Hexagon`, `Pill`), white bezel, optional gold selection ring, and exact anchor reticle at (32, 54).
 */
export function PushpinMarkerSvg({
  shape,
  color,
  label,
  size = "S",
  selected = false,
  showCrosshair = true,
  basePx = 42,
  className = "",
}: PushpinMarkerSvgProps) {
  const px = Math.round(basePx * getPushpinScale(size));
  const pillWidth = label.length >= 5 ? 46 : 38;
  const pillX = 32 - pillWidth / 2;
  const fontSize = label.length >= 5 ? 9.5 : 11;

  return (
    <svg
      width={px}
      height={px}
      viewBox="0 0 64 64"
      aria-hidden="true"
      className={`overflow-visible drop-shadow-sm ${className}`}
    >
      {/* Anchor tip at (32, 54) */}
      {showCrosshair ? (
        <g stroke="#DC2626" strokeWidth="1.4">
          <circle cx="32" cy="54" r="4.5" fill="none" />
          <line x1="25" y1="54" x2="39" y2="54" />
          <line x1="32" y1="47" x2="32" y2="61" />
        </g>
      ) : (
        <circle cx="32" cy="54" r="2.2" fill="#0F172A" />
      )}

      {/* Body shape + white bezel + optional gold selection ring */}
      {shape === "Lollipop" && (
        <>
          <line x1="32" y1="37" x2="32" y2="54" stroke="#334155" strokeWidth="2.2" />
          {selected && (
            <circle cx="32" cy="24" r="19" fill="none" stroke="#FACC15" strokeWidth="3.2" />
          )}
          <circle cx="32" cy="24" r="15" fill="#FFFFFF" stroke="#CBD5E1" strokeWidth="1.2" />
          <circle cx="32" cy="24" r="13" fill={color} />
        </>
      )}

      {shape === "Teardrop" && (
        <>
          <path
            d="M32 54 C32 54 16 35 16 23 A16 16 0 1 1 48 23 C48 35 32 54 32 54 Z"
            fill="#FFFFFF"
            stroke="#CBD5E1"
            strokeWidth="1.2"
          />
          {selected && (
            <path
              d="M32 54 C32 54 14 34 14 22 A18 18 0 1 1 50 22 C50 34 32 54 32 54 Z"
              fill="none"
              stroke="#FACC15"
              strokeWidth="2.8"
            />
          )}
          <path
            d="M32 50 C32 50 18.5 34 18.5 23 A13.5 13.5 0 1 1 45.5 23 C45.5 34 32 50 32 50 Z"
            fill={color}
          />
        </>
      )}

      {shape === "Hexagon" && (
        <>
          <line x1="32" y1="39" x2="32" y2="54" stroke="#334155" strokeWidth="2.2" />
          {selected && (
            <polygon
              points="32,4 50,14 50,34 32,44 14,34 14,14"
              fill="none"
              stroke="#FACC15"
              strokeWidth="3"
            />
          )}
          <polygon
            points="32,7 47,15.5 47,32.5 32,41 17,32.5 17,15.5"
            fill="#FFFFFF"
            stroke="#CBD5E1"
            strokeWidth="1.2"
          />
          <polygon
            points="32,9.5 44.5,16.8 44.5,31.2 32,38.5 19.5,31.2 19.5,16.8"
            fill={color}
          />
        </>
      )}

      {shape === "Pill" && (
        <>
          <line x1="32" y1="35" x2="32" y2="54" stroke="#334155" strokeWidth="2.2" />
          {selected && (
            <rect
              x={pillX - 3}
              y="9"
              width={pillWidth + 6}
              height="28"
              rx="14"
              fill="none"
              stroke="#FACC15"
              strokeWidth="3"
            />
          )}
          <rect
            x={pillX}
            y="11"
            width={pillWidth}
            height="24"
            rx="12"
            fill="#FFFFFF"
            stroke="#CBD5E1"
            strokeWidth="1.2"
          />
          <rect x={pillX + 2} y="13" width={pillWidth - 4} height="20" rx="10" fill={color} />
        </>
      )}

      {/* Label text or center dot */}
      {label ? (
        <text
          x="32"
          y="24.5"
          textAnchor="middle"
          dominantBaseline="central"
          fill="#FFFFFF"
          fontFamily="ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace"
          fontWeight="700"
          fontSize={fontSize}
        >
          {label}
        </text>
      ) : (
        <circle cx="32" cy="24" r="3.5" fill="#FFFFFF" fillOpacity="0.92" />
      )}
    </svg>
  );
}
