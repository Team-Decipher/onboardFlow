"use client";

import React from "react";
import { OnboardingCaseItem } from "@/features/onboarding/types/onboarding.types";

export function ReviewerCell({ item }: { item: OnboardingCaseItem }) {
  const isUnassignedText =
    !item.reviewerName ||
    item.reviewerName === "No reviewer assigned" ||
    item.reviewerName === "Unassigned";
  const showMissingReviewerAmber = Boolean(
    item.isUnrouted && item.hasAssignedReviewer === false
  );

  if (showMissingReviewerAmber) {
    return (
      <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-medium bg-[#fef3c7] text-[#b45309]">
        <svg className="w-3.5 h-3.5 shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24">
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            strokeWidth={2}
            d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z"
          />
        </svg>
        <span>No reviewer assigned</span>
      </span>
    );
  }

  if (isUnassignedText) {
    return <span className="text-xs text-slate-400 italic">No reviewer assigned</span>;
  }

  return <span>{item.reviewerName}</span>;
}
