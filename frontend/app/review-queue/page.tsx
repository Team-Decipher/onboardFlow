"use client";

import React, { useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { StatusBadge } from "@/features/onboarding/components/StatusBadge";
import { getMyReviewQueue } from "@/features/approvals/api";
import { ReviewerQueueItem, ReviewerQueueSummary } from "@/features/approvals/types";
import {
  formatDueDateDisplay,
  formatShortDate,
  isDueTodayUtc,
} from "@/features/approvals/utils";

const EMPTY_SUMMARY: ReviewerQueueSummary = {
  pendingCount: 0,
  dueTodayCount: 0,
  overdueCount: 0,
  oldestOverdueDays: 0,
  completedThisWeekCount: 0,
};

export default function ReviewQueuePage() {
  const router = useRouter();

  const [items, setItems] = useState<ReviewerQueueItem[]>([]);
  const [summary, setSummary] = useState<ReviewerQueueSummary>(EMPTY_SUMMARY);
  const [search, setSearch] = useState("");
  const [dueDateFilter, setDueDateFilter] = useState("all");
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [flashMessage, setFlashMessage] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    let ignore = false;

    const loadQueue = async () => {
      try {
        const res = await getMyReviewQueue({
          search,
          dueDate: dueDateFilter,
        });

        if (ignore) return;

        if (typeof window !== "undefined") {
          const flash = sessionStorage.getItem("onboardflow_queue_flash");
          if (flash) {
            setFlashMessage(flash);
            sessionStorage.removeItem("onboardflow_queue_flash");
          }
        }

        if (res.ok && res.data) {
          setSummary(res.data.summary);
          setItems(res.data.items);
          setError(null);
        } else {
          setError(res.message || "Unable to load your review queue right now.");
        }
      } catch {
        if (!ignore) {
          setError("Unable to reach the server. Check your connection and try again.");
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    };

    loadQueue();
    return () => {
      ignore = true;
    };
  }, [search, dueDateFilter, reloadTick]);

  const hasActiveFilters = search.trim().length > 0 || dueDateFilter !== "all";

  const handleSearchChange = (value: string) => {
    setLoading(true);
    setSearch(value);
  };

  const handleDueDateChange = (value: string) => {
    setLoading(true);
    setDueDateFilter(value);
  };

  const handleClearFilters = () => {
    setLoading(true);
    setSearch("");
    setDueDateFilter("all");
  };

  const handleRetry = () => {
    setLoading(true);
    setError(null);
    setReloadTick((prev) => prev + 1);
  };

  return (
    <RoleGuard allowedRoles={["Reviewer"]}>
      <WorkspaceLayout breadcrumb="My review queue">
        <div className="max-w-7xl mx-auto space-y-6">
          {/* Header */}
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
            <div>
              <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900">
                My review queue
              </h1>
              <p className="text-sm text-slate-500 mt-1">
                Review documents assigned to you, in priority order.
              </p>
            </div>
          </div>

          {/* 3 KPI Summary Cards */}
          <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
            {/* Pending reviews */}
            <div className="bg-white rounded-2xl border border-slate-200/80 p-5 shadow-2xs">
              <div className="text-xs font-medium text-slate-500">Pending reviews</div>
              <div className="mt-2 flex items-baseline gap-2.5">
                <span className="text-3xl font-bold tracking-tight text-slate-900">
                  {summary.pendingCount}
                </span>
                <span className="text-xs font-medium text-[#0b7c74]">
                  {summary.dueTodayCount} due today
                </span>
              </div>
            </div>

            {/* Overdue */}
            <div className="bg-white rounded-2xl border border-slate-200/80 p-5 shadow-2xs">
              <div className="text-xs font-medium text-slate-500">Overdue</div>
              <div className="mt-2 flex items-baseline gap-2.5">
                <span
                  className={`text-3xl font-bold tracking-tight ${
                    summary.overdueCount > 0 ? "text-[#b45309]" : "text-slate-900"
                  }`}
                >
                  {summary.overdueCount}
                </span>
                <span className="text-xs text-slate-500">
                  {summary.overdueCount > 0
                    ? `Oldest overdue: ${summary.oldestOverdueDays} ${
                        summary.oldestOverdueDays === 1 ? "day" : "days"
                      }`
                    : "All items on track"}
                </span>
              </div>
            </div>

            {/* Completed this week */}
            <div className="bg-white rounded-2xl border border-slate-200/80 p-5 shadow-2xs">
              <div className="text-xs font-medium text-slate-500">Completed this week</div>
              <div className="mt-2 flex items-baseline gap-2.5">
                <span className="text-3xl font-bold tracking-tight text-slate-900">
                  {summary.completedThisWeekCount}
                </span>
                <span className="text-xs text-slate-500">Decisions submitted</span>
              </div>
            </div>
          </div>

          {/* Search & Filter Bar */}
          <div className="flex flex-wrap items-center gap-3">
            <div className="relative flex-1 min-w-[240px] max-w-sm">
              <input
                type="text"
                aria-label="Search document or case"
                placeholder="Search document or case"
                value={search}
                onChange={(e) => handleSearchChange(e.target.value)}
                className="w-full pl-3.5 pr-4 py-2 text-xs bg-white border border-slate-200 rounded-xl text-slate-800 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#0b7c74] focus:border-transparent transition-all shadow-2xs"
              />
            </div>

            <div className="relative">
              <select
                aria-label="Filter by due date"
                value={dueDateFilter}
                onChange={(e) => handleDueDateChange(e.target.value)}
                className="appearance-none bg-white border border-slate-200 rounded-xl px-3.5 py-2 pr-8 text-xs text-slate-700 focus:outline-none focus:ring-2 focus:ring-[#0b7c74] shadow-2xs cursor-pointer"
              >
                <option value="all">Due date: All</option>
                <option value="overdue">Due date: Overdue</option>
                <option value="today">Due date: Today</option>
                <option value="this_week">Due date: This week</option>
                <option value="upcoming">Due date: Upcoming</option>
              </select>
              <div className="pointer-events-none absolute inset-y-0 right-2.5 flex items-center text-slate-400">
                <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    strokeWidth={2}
                    d="M19 9l-7 7-7-7"
                  />
                </svg>
              </div>
            </div>

            {hasActiveFilters && (
              <button
                type="button"
                onClick={handleClearFilters}
                className="px-3 py-2 text-xs font-medium text-slate-600 hover:text-slate-900 bg-white border border-slate-200 rounded-xl transition-colors cursor-pointer"
              >
                Clear filters
              </button>
            )}
          </div>

          {/* Flash confirmation banner after Return for correction */}
          {flashMessage && (
            <div
              role="status"
              className="rounded-2xl border border-emerald-200 bg-emerald-50 px-5 py-3.5 flex items-center justify-between gap-4"
            >
              <p className="text-xs font-medium text-emerald-900">{flashMessage}</p>
              <button
                type="button"
                onClick={() => setFlashMessage(null)}
                className="text-xs font-semibold text-emerald-700 hover:text-emerald-950 cursor-pointer shrink-0"
              >
                Dismiss
              </button>
            </div>
          )}

          {/* Error Banner */}
          {error && (
            <div className="rounded-2xl border border-rose-200 bg-rose-50 px-5 py-4 flex items-center justify-between gap-4">
              <p className="text-xs font-medium text-rose-700">{error}</p>
              <button
                type="button"
                onClick={handleRetry}
                className="px-3 py-1.5 rounded-lg bg-white border border-rose-200 text-xs font-semibold text-rose-700 hover:bg-rose-100 transition-colors cursor-pointer shrink-0"
              >
                Retry
              </button>
            </div>
          )}

          {/* Review Queue Table or Empty State */}
          {!loading && !error && items.length === 0 ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-12 text-center shadow-2xs">
              <div className="mx-auto w-12 h-12 rounded-2xl bg-[#eef7f6] text-[#0b7c74] flex items-center justify-center mb-4">
                <svg className="w-6 h-6" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    strokeWidth={1.8}
                    d="M9 12l2 2 4-4m6 2a9 9 0 11-18 0 9 9 0 0118 0z"
                  />
                </svg>
              </div>
              <h2 className="text-base font-semibold text-slate-900">
                {hasActiveFilters
                  ? "No matching documents in your queue"
                  : "No documents awaiting your review"}
              </h2>
              <p className="text-xs text-slate-500 mt-1 max-w-md mx-auto">
                {hasActiveFilters
                  ? "Try adjusting your search query or due date filter to see assigned tasks."
                  : "When an onboarding manager assigns and routes documents to you, they will appear here in priority order."}
              </p>
              {hasActiveFilters && (
                <button
                  type="button"
                  onClick={handleClearFilters}
                  className="mt-4 inline-flex items-center px-4 py-2 rounded-xl bg-[#0b7c74] hover:bg-[#096b64] text-white text-xs font-semibold transition-colors cursor-pointer"
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
            <div className="bg-white rounded-2xl border border-slate-200/80 shadow-2xs overflow-hidden">
              <div className="overflow-x-auto">
                <table className="w-full text-left border-collapse">
                  <thead>
                    <tr className="border-b border-slate-100 bg-slate-50/60">
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">
                        Checklist item / Client / Case
                      </th>
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">
                        Stage
                      </th>
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">
                        Uploaded date
                      </th>
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">
                        Due date
                      </th>
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase">
                        Status
                      </th>
                      <th className="py-3 px-6 text-[11px] font-semibold tracking-wider text-slate-400 uppercase text-right">
                        Action
                      </th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {loading ? (
                      <tr>
                        <td colSpan={6} className="py-12 text-center text-xs text-slate-400">
                          <div className="flex items-center justify-center gap-2">
                            <div className="w-4 h-4 border-2 border-[#0b7c74] border-t-transparent rounded-full animate-spin" />
                            <span>Loading assigned documents...</span>
                          </div>
                        </td>
                      </tr>
                    ) : (
                      items.map((item) => {
                        const dueToday = isDueTodayUtc(item.dueDate);
                        const dueLabel = formatDueDateDisplay(item.dueDate);

                        return (
                          <tr
                            key={item.approvalStepId}
                            onClick={() => router.push(`/review-queue/${item.approvalStepId}`)}
                            className="hover:bg-slate-50/70 transition-colors cursor-pointer group"
                          >
                            <td className="py-4 px-6">
                              <div className="font-semibold text-slate-900 text-sm">
                                {item.checklistItemName}
                              </div>
                              <div className="text-xs text-slate-500 mt-0.5">
                                {item.clientOrganisationName} · {item.caseCode}
                              </div>
                              <div className="text-[11px] text-slate-400 mt-0.5">
                                {item.fileName} (v{item.versionNumber})
                              </div>
                            </td>

                            <td className="py-4 px-6 text-xs font-medium text-slate-700">
                              <div>{item.stepName || item.stageName}</div>
                              {item.totalSteps && item.totalSteps > 1 && (
                                <div className="text-[11px] text-slate-400 mt-0.5">
                                  Step {item.sequenceOrder} of {item.totalSteps}
                                </div>
                              )}
                            </td>

                            <td className="py-4 px-6 text-xs text-slate-600">
                              {formatShortDate(item.uploadedAt)}
                            </td>

                            <td className="py-4 px-6 text-xs">
                              <span
                                className={
                                  item.isOverdue
                                    ? "font-semibold text-[#b45309]"
                                    : dueToday
                                    ? "font-semibold text-[#0b7c74]"
                                    : "text-slate-600"
                                }
                              >
                                {dueLabel}
                              </span>
                            </td>

                            <td className="py-4 px-6">
                              <StatusBadge status={item.status} />
                            </td>

                            <td
                              className="py-4 px-6 text-right"
                              onClick={(e) => e.stopPropagation()}
                            >
                              <Link
                                href={`/review-queue/${item.approvalStepId}`}
                                className="inline-flex items-center gap-1 text-xs font-semibold text-[#0b7c74] hover:text-[#096b64] transition-colors"
                              >
                                <span>Review</span>
                                <span aria-hidden="true">→</span>
                              </Link>
                            </td>
                          </tr>
                        );
                      })
                    )}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}
