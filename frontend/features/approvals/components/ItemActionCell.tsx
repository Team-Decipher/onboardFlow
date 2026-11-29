"use client";

import React, { useState } from "react";
import { useAuth } from "@/features/auth/hooks/useAuth";
import {
  OnboardingCaseItem,
  RouteDocumentResponse,
} from "@/features/onboarding/types/onboarding.types";
import { routeChecklistItemToReviewer } from "../api";

interface ItemActionCellProps {
  caseId: string;
  item: OnboardingCaseItem;
  defaultLabel: string;
  onDefaultAction: (item: OnboardingCaseItem) => void;
  onRouteResult: (
    item: OnboardingCaseItem,
    ok: boolean,
    response: RouteDocumentResponse | null,
    errorMessage?: string
  ) => void;
}

export function ItemActionCell({
  caseId,
  item,
  defaultLabel,
  onDefaultAction,
  onRouteResult,
}: ItemActionCellProps) {
  const { user } = useAuth();
  const [routing, setRouting] = useState(false);

  const canManagerRoute =
    user?.role === "Administrator" || user?.role === "OnboardingManager";
  const isApproved = item.status.toLowerCase() === "approved";

  const showRouteButton = Boolean(
    canManagerRoute &&
      item.isUploaded &&
      !item.isRouted &&
      item.hasAssignedReviewer &&
      !isApproved
  );

  if (!showRouteButton) {
    return (
      <button
        type="button"
        onClick={() => onDefaultAction(item)}
        className="text-xs font-semibold text-[#0b7c74] hover:text-[#096b64] cursor-pointer transition-colors"
      >
        {defaultLabel}
      </button>
    );
  }

  const handleClick = async () => {
    setRouting(true);
    try {
      const { ok, data } = await routeChecklistItemToReviewer(caseId, item.id);
      onRouteResult(item, ok, data);
    } catch (err: unknown) {
      onRouteResult(
        item,
        false,
        null,
        err instanceof Error ? err.message : "Error routing document to reviewer."
      );
    } finally {
      setRouting(false);
    }
  };

  return (
    <button
      type="button"
      disabled={routing}
      onClick={handleClick}
      className="inline-flex items-center justify-center px-3 py-1.5 rounded-lg bg-[#0b7c74] hover:bg-[#096b64] text-white text-xs font-semibold shadow-2xs transition-colors disabled:opacity-50 cursor-pointer"
    >
      {routing ? "Routing..." : "Route to reviewer"}
    </button>
  );
}
