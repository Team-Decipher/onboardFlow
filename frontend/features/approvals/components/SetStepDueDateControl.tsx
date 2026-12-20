"use client";

import React, { useId, useState } from "react";
import { useAuth } from "@/features/auth/hooks/useAuth";
import { setApprovalStepDueDate } from "../api";
import { SetStepDueDateResponse } from "../types";
import { formatShortDate } from "../utils";
import {
  isNonPendingItemStatus,
  isReassignablePendingStatus,
} from "./ReassignPendingReviewCard";

export interface SetStepDueDateControlProps {
  stepId: string;
  stepStatus: string;
  checklistItemStatus?: string | null;
  currentDueDate?: string | null;
  onUpdated?: (message: string, response: SetStepDueDateResponse) => void | Promise<void>;
}

function getTodayLocalYmd(): string {
  const now = new Date();
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, "0");
  const day = String(now.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

function extractDateYmd(iso?: string | null): string {
  if (!iso) return "";
  const match = iso.match(/^(\d{4}-\d{2}-\d{2})/);
  if (match) return match[1];
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return "";
  return parsed.toISOString().slice(0, 10);
}

export function SetStepDueDateControl({
  stepId,
  stepStatus,
  checklistItemStatus,
  currentDueDate,
  onUpdated,
}: SetStepDueDateControlProps) {
  const { user } = useAuth();
  const inputId = useId();
  const canEdit =
    user?.role === "Administrator" || user?.role === "OnboardingManager";
  const isPending =
    isReassignablePendingStatus(stepStatus) &&
    !isNonPendingItemStatus(checklistItemStatus);

  const [isOpen, setIsOpen] = useState(false);
  const [selectedDate, setSelectedDate] = useState(() => extractDateYmd(currentDueDate));
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);

  if (!canEdit || !isPending) {
    return null;
  }

  const todayYmd = getTodayLocalYmd();
  const currentYmd = extractDateYmd(currentDueDate);
  const currentHelperText = currentDueDate
    ? `Currently ${formatShortDate(currentDueDate)}`
    : "No due date";

  const isSaveDisabled =
    saving ||
    !selectedDate ||
    selectedDate === currentYmd ||
    selectedDate < todayYmd;

  const handleOpen = () => {
    setSelectedDate(extractDateYmd(currentDueDate));
    setError(null);
    setSuccessMessage(null);
    setIsOpen(true);
  };

  const handleCancel = () => {
    setSelectedDate(extractDateYmd(currentDueDate));
    setError(null);
    setIsOpen(false);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSaveDisabled) return;

    setSaving(true);
    setError(null);
    setSuccessMessage(null);

    try {
      const result = await setApprovalStepDueDate(stepId, selectedDate);
      if (!result.ok || !result.data) {
        setError(result.message || `Unable to update due date (${result.status}).`);
        return;
      }

      const formattedDate = formatShortDate(result.data.dueDate);
      const msg = `Due date updated to ${formattedDate}.`;
      setSuccessMessage(msg);
      setIsOpen(false);
      if (onUpdated) {
        await onUpdated(msg, result.data);
      }
    } catch {
      setError("Network error while updating due date. Please try again.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="mt-1.5 space-y-2 text-left">
      {!isOpen && (
        <button
          type="button"
          onClick={handleOpen}
          className="text-[11px] font-semibold text-[#0b7c74] hover:text-[#096b64] underline underline-offset-2 transition cursor-pointer"
        >
          Change due date
        </button>
      )}

      {isOpen && (
        <form
          onSubmit={handleSubmit}
          className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-3 min-w-[260px]"
        >
          <div>
            <h3 className="text-sm font-bold text-slate-900">Change due date</h3>
            <p className="text-xs text-slate-400 mt-0.5 font-medium">
              {currentHelperText}
            </p>
          </div>

          <div>
            <label
              htmlFor={inputId}
              className="block text-slate-500 font-semibold text-xs mb-1.5"
            >
              Due date
            </label>
            <input
              id={inputId}
              type="date"
              min={todayYmd}
              value={selectedDate}
              disabled={saving}
              onChange={(e) => {
                setSelectedDate(e.target.value);
                setError(null);
              }}
              className="w-full px-3.5 py-2.5 bg-white border border-slate-200 rounded-lg text-slate-700 text-xs font-medium focus:outline-none focus:ring-2 focus:ring-blue-500/20 focus:border-blue-500 disabled:bg-slate-50 disabled:text-slate-400"
            />
          </div>

          {error && (
            <div
              role="alert"
              className="p-3 bg-rose-50 border border-rose-200 text-rose-700 text-xs rounded-lg font-medium"
            >
              {error}
            </div>
          )}

          <div className="flex items-center gap-3 pt-1">
            <button
              type="submit"
              disabled={isSaveDisabled}
              className="px-4 py-2 bg-[#0b7c74] hover:bg-[#096b64] text-white disabled:bg-slate-100 disabled:text-slate-400 text-xs font-semibold rounded-lg border border-transparent disabled:border-slate-200 transition cursor-pointer disabled:cursor-not-allowed"
            >
              {saving ? "Saving..." : "Save"}
            </button>
            <button
              type="button"
              disabled={saving}
              onClick={handleCancel}
              className="px-4 py-2 text-slate-500 hover:text-slate-800 text-xs font-medium transition cursor-pointer disabled:opacity-50"
            >
              Cancel
            </button>
          </div>
        </form>
      )}

      {successMessage && (
        <div
          role="status"
          className="p-2.5 bg-emerald-50 border border-emerald-200 text-emerald-700 text-[11px] rounded-lg font-medium"
        >
          {successMessage}
        </div>
      )}
    </div>
  );
}
