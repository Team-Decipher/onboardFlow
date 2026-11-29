"use client";

import React from "react";

interface CaseRoutingWarningBannerProps {
  warnings?: string[];
  manualWarning?: string | null;
  onDismissManualWarning?: () => void;
}

export function CaseRoutingWarningBanner({
  warnings,
  manualWarning,
  onDismissManualWarning,
}: CaseRoutingWarningBannerProps) {
  const hasWarnings = Boolean((warnings && warnings.length > 0) || manualWarning);
  if (!hasWarnings) return null;

  return (
    <div
      role="alert"
      className="bg-[#fffbeb] border border-[#fef3c7] rounded-xl p-4 flex items-start justify-between gap-3"
    >
      <div className="flex items-start gap-3">
        <div className="text-amber-500 mt-0.5 shrink-0">
          <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
            <path
              strokeLinecap="round"
              strokeLinejoin="round"
              strokeWidth={2}
              d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z"
            />
          </svg>
        </div>
        <div>
          <div className="text-xs font-bold text-amber-900">
            Uploaded document not routed for review
          </div>
          <div className="text-xs text-amber-800 mt-0.5 space-y-1">
            {manualWarning && <p>{manualWarning}</p>}
            {warnings?.map((warn, idx) => (
              <p key={idx}>{warn}</p>
            ))}
          </div>
        </div>
      </div>
      {manualWarning && onDismissManualWarning && (
        <button
          type="button"
          onClick={onDismissManualWarning}
          className="text-amber-700 hover:text-amber-900 font-bold text-xs cursor-pointer"
        >
          &times;
        </button>
      )}
    </div>
  );
}
