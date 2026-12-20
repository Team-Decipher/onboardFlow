"use client";

import React, { useEffect, useState } from "react";
import { useAuth } from "@/features/auth/hooks/useAuth";

export interface PendingReviewStepItem {
  id: string;
  label: string;
  currentReviewerName: string;
  currentReviewerId?: string | null;
}

const REASSIGNABLE_PENDING_STATUSES = new Set([
  "pending",
  "pending review",
  "pendingreview",
  "in review",
  "inreview",
  "overdue",
]);

const NON_PENDING_ITEM_STATUSES = new Set([
  "approved",
  "rejected",
  "completed",
  "complete",
  "missing",
  "not uploaded",
  "needs correction",
  "needscorrection",
  "skipped",
  "reassigned",
]);

export function isReassignablePendingStatus(status?: string | null): boolean {
  if (!status) return false;
  return REASSIGNABLE_PENDING_STATUSES.has(status.trim().toLowerCase());
}

export function isNonPendingItemStatus(status?: string | null): boolean {
  if (!status) return false;
  return NON_PENDING_ITEM_STATUSES.has(status.trim().toLowerCase());
}

interface ActiveReviewerOption {
  id: string;
  fullName: string;
  email: string;
  role: string;
}

interface ReassignPendingReviewCardProps {
  pendingSteps: PendingReviewStepItem[];
  onReassigned?: (message: string) => void | Promise<void>;
}

export function ReassignPendingReviewCard({
  pendingSteps,
  onReassigned,
}: ReassignPendingReviewCardProps) {
  const { user } = useAuth();
  const canReassign = user?.role === "Administrator" || user?.role === "OnboardingManager";

  const [reviewers, setReviewers] = useState<ActiveReviewerOption[]>([]);
  const [reviewersError, setReviewersError] = useState<string | null>(null);
  const [selectedStepId, setSelectedStepId] = useState<string>("");
  const [selectedReviewerId, setSelectedReviewerId] = useState<string>("");
  const [reassigning, setReassigning] = useState<boolean>(false);
  const [reassignError, setReassignError] = useState<string | null>(null);
  const [reassignSuccess, setReassignSuccess] = useState<string | null>(null);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    if (!canReassign) return;
    let isCancelled = false;

    async function fetchActiveReviewers() {
      try {
        const token = localStorage.getItem("onboardflow_token");
        const headers: HeadersInit = token ? { Authorization: `Bearer ${token}` } : {};
        const res = await fetch(`${apiUrl}/api/approval-steps/reviewers`, { headers });
        if (isCancelled) return;

        if (res.ok) {
          const data: ActiveReviewerOption[] = await res.json();
          setReviewers(data);
          setReviewersError(null);
        } else {
          setReviewersError("Unable to load active reviewers.");
        }
      } catch {
        if (!isCancelled) {
          setReviewersError("Unable to reach the server to load active reviewers.");
        }
      }
    }

    fetchActiveReviewers();

    return () => {
      isCancelled = true;
    };
  }, [canReassign, apiUrl]);

  const activePendingStep =
    pendingSteps.find((s) => s.id === selectedStepId) ?? pendingSteps[0] ?? null;

  const replacementOptions = reviewers.filter(
    (r) => r.id !== activePendingStep?.currentReviewerId
  );

  const handleReassign = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!activePendingStep || !selectedReviewerId || !canReassign) return;

    setReassigning(true);
    setReassignError(null);
    setReassignSuccess(null);

    try {
      const token = localStorage.getItem("onboardflow_token");
      const headers: HeadersInit = {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      };

      const res = await fetch(`${apiUrl}/api/approval-steps/${activePendingStep.id}/reassign`, {
        method: "POST",
        headers,
        body: JSON.stringify({ newReviewerId: selectedReviewerId }),
      });

      if (!res.ok) {
        const body = (await res.json().catch(() => null)) as { message?: string } | null;
        if (res.status === 401) {
          setReassignError("Your session has expired. Please sign in again.");
        } else if (res.status === 403) {
          setReassignError("You do not have permission to reassign reviewers.");
        } else if (res.status === 404) {
          setReassignError(body?.message || "The selected approval step was not found.");
        } else {
          setReassignError(body?.message || `Unable to reassign reviewer (${res.status}).`);
        }
        return;
      }

      const payload = (await res.json()) as {
        previousReviewerName: string;
        newReviewerName: string;
      };

      const successMsg = `Pending review reassigned from ${payload.previousReviewerName} to ${payload.newReviewerName}.`;
      setSelectedReviewerId("");
      setReassignSuccess(successMsg);
      if (onReassigned) {
        await onReassigned(successMsg);
      }
    } catch {
      setReassignError("Network error while reassigning reviewer. Please try again.");
    } finally {
      setReassigning(false);
    }
  };

  return (
    <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
      <div>
        <h2 className="text-base font-bold text-slate-900">Reassign a pending review</h2>
        <p className="text-xs text-slate-400 mt-0.5 font-medium">
          Managers and Administrators may reassign pending review steps to another active reviewer.
        </p>
      </div>

      {!canReassign ? (
        <div className="p-4 bg-slate-50 border border-slate-200 rounded-xl text-xs text-slate-500 font-medium">
          Only Onboarding Managers and Administrators can reassign pending reviews.
        </div>
      ) : !activePendingStep ? (
        <div className="p-4 bg-slate-50 border border-slate-200 rounded-xl text-xs text-slate-500 font-medium">
          No pending approval steps are currently available to reassign.
        </div>
      ) : (
        <form onSubmit={handleReassign} className="space-y-4">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 text-xs">
            <div>
              <label className="block text-slate-500 font-semibold mb-1.5">Pending task</label>
              {pendingSteps.length > 1 ? (
                <select
                  value={activePendingStep.id}
                  onChange={(e) => {
                    setSelectedStepId(e.target.value);
                    setSelectedReviewerId("");
                    setReassignError(null);
                    setReassignSuccess(null);
                  }}
                  disabled={reassigning}
                  className="w-full px-3.5 py-2.5 bg-white border border-slate-200 rounded-lg text-slate-700 text-xs font-medium focus:outline-none focus:ring-2 focus:ring-blue-500/20 focus:border-blue-500"
                >
                  {pendingSteps.map((step) => (
                    <option key={step.id} value={step.id}>
                      {step.label}
                    </option>
                  ))}
                </select>
              ) : (
                <input
                  type="text"
                  readOnly
                  value={activePendingStep.label}
                  className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
                />
              )}
            </div>
            <div>
              <label className="block text-slate-500 font-semibold mb-1.5">Current reviewer</label>
              <input
                type="text"
                readOnly
                value={activePendingStep.currentReviewerName}
                className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
              />
            </div>
          </div>

          <div>
            <label className="block text-slate-500 font-semibold text-xs mb-1.5">
              Replacement reviewer
            </label>
            <select
              value={selectedReviewerId}
              onChange={(e) => {
                setSelectedReviewerId(e.target.value);
                setReassignError(null);
                setReassignSuccess(null);
              }}
              disabled={reassigning || replacementOptions.length === 0}
              className="w-full px-3.5 py-2.5 bg-white border border-slate-200 rounded-lg text-slate-700 text-xs font-medium focus:outline-none focus:ring-2 focus:ring-blue-500/20 focus:border-blue-500 disabled:bg-slate-50 disabled:text-slate-400"
            >
              <option value="">
                {replacementOptions.length === 0
                  ? "No other active reviewers available"
                  : "Select reviewer"}
              </option>
              {replacementOptions.map((rev) => (
                <option key={rev.id} value={rev.id}>
                  {rev.fullName} ({rev.email})
                </option>
              ))}
            </select>
          </div>

          {reviewersError && (
            <div className="p-3 bg-rose-50 border border-rose-200 text-rose-700 text-xs rounded-lg font-medium">
              {reviewersError}
            </div>
          )}

          {reassignError && (
            <div className="p-3 bg-rose-50 border border-rose-200 text-rose-700 text-xs rounded-lg font-medium">
              {reassignError}
            </div>
          )}

          {reassignSuccess && (
            <div className="p-3 bg-emerald-50 border border-emerald-200 text-emerald-700 text-xs rounded-lg font-medium">
              {reassignSuccess}
            </div>
          )}

          <div className="flex items-center gap-3 pt-1">
            <button
              type="submit"
              disabled={!selectedReviewerId || reassigning}
              className="px-4 py-2 bg-[#0b7c74] hover:bg-[#096b64] text-white disabled:bg-slate-100 disabled:text-slate-400 text-xs font-semibold rounded-lg border border-transparent disabled:border-slate-200 transition cursor-pointer disabled:cursor-not-allowed"
            >
              {reassigning ? "Reassigning..." : "Reassign pending task"}
            </button>
            <button
              type="button"
              disabled={reassigning}
              onClick={() => {
                setSelectedReviewerId("");
                setReassignError(null);
                setReassignSuccess(null);
              }}
              className="px-4 py-2 text-slate-500 hover:text-slate-800 text-xs font-medium transition cursor-pointer disabled:opacity-50"
            >
              Cancel
            </button>
          </div>
        </form>
      )}
    </div>
  );
}
