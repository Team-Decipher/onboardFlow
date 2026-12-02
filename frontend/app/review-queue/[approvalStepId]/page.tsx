"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { StatusBadge } from "@/features/onboarding/components/StatusBadge";
import { getReviewTaskDetail } from "@/features/approvals/api";
import { ReviewTaskDetail } from "@/features/approvals/types";
import {
  formatDueDateDisplay,
  formatShortDate,
  isDueTodayUtc,
} from "@/features/approvals/utils";

const STALE_TASK_FALLBACK =
  "This review task is no longer available or assigned to you. Refresh your queue.";

function ReviewDocumentDetailContent() {
  const params = useParams<{ approvalStepId: string }>();
  const router = useRouter();
  const approvalStepId = params?.approvalStepId;

  const [task, setTask] = useState<ReviewTaskDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [errorStatus, setErrorStatus] = useState<number | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [reviewComment, setReviewComment] = useState("");

  useEffect(() => {
    if (!approvalStepId) {
      return;
    }

    let ignore = false;

    const loadTask = async () => {
      try {
        const res = await getReviewTaskDetail(approvalStepId);
        if (ignore) return;

        if (res.ok && res.data) {
          setTask(res.data);
          setErrorStatus(null);
          setErrorMessage(null);
        } else {
          setTask(null);
          setErrorStatus(res.status);
          setErrorMessage(res.message || STALE_TASK_FALLBACK);
        }
      } catch {
        if (!ignore) {
          setTask(null);
          setErrorStatus(500);
          setErrorMessage("Unable to reach the server. Try returning to your queue.");
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    };

    loadTask();
    return () => {
      ignore = true;
    };
  }, [approvalStepId]);

  return (
    <RoleGuard allowedRoles={["Reviewer"]}>
      <WorkspaceLayout breadcrumb="Review document">
        <div className="max-w-7xl mx-auto space-y-6">
          {/* Top Navigation Link */}
          <div>
            <Link
              href="/review-queue"
              className="inline-flex items-center gap-1.5 text-xs font-semibold text-[#0b7c74] hover:text-[#096b64] transition-colors"
            >
              <span aria-hidden="true">←</span>
              <span>Back to review queue</span>
            </Link>
          </div>

          {loading ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-16 text-center shadow-2xs">
              <div className="flex items-center justify-center gap-2 text-xs text-slate-500">
                <div className="w-4 h-4 border-2 border-[#0b7c74] border-t-transparent rounded-full animate-spin" />
                <span>Loading document review details...</span>
              </div>
            </div>
          ) : errorMessage || !task ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-10 text-center max-w-xl mx-auto shadow-2xs">
              <div className="mx-auto w-12 h-12 rounded-2xl bg-amber-50 text-amber-700 flex items-center justify-center mb-4">
                <svg className="w-6 h-6" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    strokeWidth={1.8}
                    d="M12 9v2m0 4h.01M10.29 3.86l-7.5 13A2 2 0 004.5 20h15a2 2 0 001.71-3.14l-7.5-13a2 2 0 00-3.42 0z"
                  />
                </svg>
              </div>
              <h1 className="text-lg font-bold text-slate-900">
                {errorStatus === 403 ? "Review task not assigned to you" : "Review task unavailable"}
              </h1>
              <p className="text-xs text-slate-600 mt-2 leading-relaxed">
                {errorMessage || STALE_TASK_FALLBACK}
              </p>
              <div className="mt-6">
                <Link
                  href="/review-queue"
                  className="inline-flex items-center justify-center px-5 py-2.5 rounded-xl bg-[#0b7c74] hover:bg-[#096b64] text-white text-xs font-semibold transition-colors"
                >
                  Back to review queue
                </Link>
              </div>
            </div>
          ) : (
            <>
              {/* Header Bar */}
              <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
                <div>
                  <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900">
                    Review document
                  </h1>
                  <p className="text-sm text-slate-500 mt-1">
                    {task.checklistItemName} / {task.clientOrganisationName} / {task.caseCode}
                  </p>
                </div>

                {/* Download Slot (US-24) */}
                <div className="relative group self-start sm:self-auto">
                  <button
                    type="button"
                    disabled
                    title="Available with document download (US-24)"
                    aria-label="Download (Available with document download US-24)"
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-xl border border-slate-200 bg-white text-xs font-semibold text-slate-400 cursor-not-allowed shadow-2xs"
                  >
                    <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                      <path
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        strokeWidth={1.8}
                        d="M4 16v2a2 2 0 002 2h12a2 2 0 002-2v-2M7 10l5 5 5-5M12 15V3"
                      />
                    </svg>
                    <span>Download</span>
                  </button>
                  <div className="pointer-events-none opacity-0 group-hover:opacity-100 transition-opacity absolute right-0 top-full mt-1.5 z-10 w-max rounded-lg bg-slate-900 px-2.5 py-1.5 text-[11px] text-white shadow-md">
                    Available with document download (US-24)
                  </div>
                </div>
              </div>

              {/* Two-Column Review Workspace */}
              <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
                {/* Left Column: Document Preview Panel */}
                <section className="lg:col-span-7 bg-white rounded-2xl border border-slate-200/80 shadow-2xs overflow-hidden">
                  <div className="px-6 py-4 border-b border-slate-100 flex flex-wrap items-center justify-between gap-3 bg-slate-50/50">
                    <div className="min-w-0">
                      <div className="text-sm font-semibold text-slate-900 truncate">
                        {task.fileName}
                      </div>
                      <div className="text-xs text-slate-500 mt-0.5">
                        Version {task.versionNumber} · Uploaded {formatShortDate(task.uploadedAt)} by{" "}
                        {task.uploadedByName}
                      </div>
                    </div>
                    <span className="inline-flex items-center px-2.5 py-1 rounded-md text-[11px] font-semibold bg-slate-100 text-slate-600">
                      Preview slot (US-24)
                    </span>
                  </div>

                  <div className="p-6">
                    <div className="rounded-2xl border border-dashed border-slate-200 bg-[#f8fafb] min-h-[380px] flex flex-col items-center justify-center p-8 text-center">
                      <div className="w-14 h-14 rounded-2xl bg-white border border-slate-200 shadow-2xs flex items-center justify-center text-[#0b7c74] mb-4">
                        <svg className="w-7 h-7" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                          <path
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            strokeWidth={1.6}
                            d="M7 21h10a2 2 0 002-2V9.414a1 1 0 00-.293-.707l-5.414-5.414A1 1 0 0012.586 3H7a2 2 0 00-2 2v14a2 2 0 002 2z"
                          />
                        </svg>
                      </div>
                      <p className="text-sm font-semibold text-slate-900">{task.fileName}</p>
                      <p className="text-xs text-slate-500 mt-1">
                        Version {task.versionNumber} · Uploaded on {formatShortDate(task.uploadedAt)} by{" "}
                        {task.uploadedByName}
                      </p>
                      <div className="mt-4 max-w-md rounded-xl bg-white border border-slate-200/80 px-4 py-3 text-xs text-slate-600 leading-relaxed">
                        Inline file preview and secure Blob Storage download will be enabled with{" "}
                        <span className="font-semibold text-slate-800">US-24 (Document download)</span>.
                      </div>
                    </div>
                  </div>
                </section>

                {/* Right Column: Decision Panel */}
                <aside className="lg:col-span-5 bg-white rounded-2xl border border-slate-200/80 p-6 shadow-2xs space-y-5">
                  <div className="flex items-center justify-between gap-3">
                    <StatusBadge status={task.status} />
                    <span
                      className={`text-xs font-semibold ${
                        task.isOverdue
                          ? "text-[#b45309]"
                          : isDueTodayUtc(task.dueDate)
                          ? "text-[#0b7c74]"
                          : "text-slate-500"
                      }`}
                    >
                      Due: {formatDueDateDisplay(task.dueDate)}
                    </span>
                  </div>

                  <div>
                    <h2 className="text-lg font-bold text-slate-900">{task.stageName}</h2>
                    <p className="text-xs text-slate-500 mt-1">
                      Step {task.stepNumber} of {task.totalSteps} · Assigned to{" "}
                      {task.assignedReviewerName}
                    </p>
                  </div>

                  {/* Before you decide */}
                  <div className="rounded-xl border border-slate-200/80 bg-[#f8fafb] p-4">
                    <div className="text-xs font-semibold text-slate-800">Before you decide</div>
                    <p className="text-xs text-slate-600 mt-1.5 leading-relaxed">
                      {task.checklistInstructions}
                    </p>
                  </div>

                  {/* Review comment input slot (wired in US-28 / US-29) */}
                  <div>
                    <label
                      htmlFor="review-comment"
                      className="block text-xs font-semibold text-slate-700 mb-1.5"
                    >
                      Review comment
                    </label>
                    <textarea
                      id="review-comment"
                      rows={4}
                      value={reviewComment}
                      onChange={(e) => setReviewComment(e.target.value)}
                      placeholder="Add a note for the client..."
                      className="w-full rounded-xl border border-slate-200 bg-white px-3.5 py-2.5 text-xs text-slate-800 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#0b7c74] focus:border-transparent"
                    />
                  </div>

                  {/* Ready-to-wire decision buttons (US-28 / US-29) */}
                  <div className="space-y-2.5">
                    <button
                      type="button"
                      disabled
                      title="Approval decision submission will be enabled in US-28"
                      className="w-full py-2.5 px-4 rounded-xl bg-[#0b7c74]/55 text-white text-xs font-semibold cursor-not-allowed"
                    >
                      Approve document
                    </button>
                    <button
                      type="button"
                      disabled
                      title="Return for correction will be enabled in US-29"
                      className="w-full py-2.5 px-4 rounded-xl border border-slate-200 bg-slate-50 text-slate-400 text-xs font-semibold cursor-not-allowed"
                    >
                      Return for correction
                    </button>
                    <button
                      type="button"
                      onClick={() => {
                        const stepId = approvalStepId ?? "";
                        const trimmed = reviewComment.trim();
                        if (typeof window !== "undefined" && stepId) {
                          if (trimmed) {
                            sessionStorage.setItem(
                              `onboardflow_reject_draft_${stepId}`,
                              trimmed
                            );
                          } else {
                            sessionStorage.removeItem(
                              `onboardflow_reject_draft_${stepId}`
                            );
                          }
                        }
                        router.push(
                          `/review-queue/${encodeURIComponent(stepId)}/reject`
                        );
                      }}
                      className="w-full py-2.5 px-4 rounded-xl bg-[#b9382c] hover:bg-[#a12f24] text-white text-xs font-semibold transition-colors cursor-pointer"
                    >
                      Reject document
                    </button>
                    <p className="text-[11px] text-slate-400 text-center">
                      Decision actions connect to US-28 (Approve) and US-29 (Return for correction / Reject).
                    </p>
                  </div>

                  {/* Version Summary Footer */}
                  <div className="pt-4 border-t border-slate-100 text-xs text-slate-500">
                    Version {task.versionNumber} · Uploaded by {task.uploadedByName} on{" "}
                    {formatShortDate(task.uploadedAt)}
                  </div>
                </aside>
              </div>
            </>
          )}
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}

export default function ReviewDocumentDetailPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f3f6f7] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
          Loading document review details...
        </div>
      }
    >
      <ReviewDocumentDetailContent />
    </Suspense>
  );
}
