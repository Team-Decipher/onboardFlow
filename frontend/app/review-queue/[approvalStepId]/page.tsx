"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { DocumentDownloadButton } from "@/features/documents/components/DocumentDownloadButton";
import { DocumentVersionHistory } from "@/features/documents/components/DocumentVersionHistory";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { StatusBadge } from "@/features/onboarding/components/StatusBadge";
import { approveApprovalStep, getReviewTaskDetail } from "@/features/approvals/api";
import { ApproveStepResponse, ReviewTaskDetail } from "@/features/approvals/types";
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
  const [isConfirmOpen, setIsConfirmOpen] = useState(false);
  const [isApproving, setIsApproving] = useState(false);
  const [approvalResult, setApprovalResult] = useState<ApproveStepResponse | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [staleConflict, setStaleConflict] = useState(false);

  const isAlreadyApproved =
    Boolean(approvalResult) || task?.status?.trim().toLowerCase() === "approved";

  const handleOpenConfirm = () => {
    if (!task || isAlreadyApproved || isApproving) return;
    setActionError(null);
    setStaleConflict(false);
    setIsConfirmOpen(true);
  };

  const handleCancelConfirm = () => {
    if (isApproving) return;
    setIsConfirmOpen(false);
  };

  const handleConfirmApproval = async () => {
    if (!task || isAlreadyApproved || isApproving) return;

    setIsApproving(true);
    setActionError(null);
    setStaleConflict(false);

    try {
      const res = await approveApprovalStep(task.approvalStepId, reviewComment);

      if (res.ok && res.data) {
        setTask((prev) =>
          prev
            ? {
                ...prev,
                status: res.data?.stepStatus || "Approved",
              }
            : prev
        );
        setApprovalResult(res.data);
        setIsConfirmOpen(false);
        return;
      }

      if (res.status === 401) {
        setActionError(res.message || "Your session has expired. Please log in again.");
      } else if (res.status === 403) {
        setActionError(res.message || "You are not assigned as the reviewer for this approval step.");
      } else if (res.status === 404) {
        setActionError(res.message || "This approval step could not be found.");
      } else if (res.status === 409) {
        setStaleConflict(true);
        setActionError(
          res.message || "This approval step is no longer pending (already decided, rejected, or cancelled). Refresh your queue."
        );
      } else {
        setActionError(res.message || "Unable to approve this document. Please try again.");
      }
      setIsConfirmOpen(false);
    } catch {
      setActionError("Unable to reach the server. Check your connection and try again.");
      setIsConfirmOpen(false);
    } finally {
      setIsApproving(false);
    }
  };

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

    void loadTask();
    return () => {
      ignore = true;
    };
  }, [approvalStepId]);

  const stepTitle = task ? task.stepName || task.stageName : "";
  const isFinalStep = task ? task.stepNumber >= task.totalSteps : true;

  return (
    <RoleGuard allowedRoles={["Reviewer"]}>
      <WorkspaceLayout breadcrumb="Review document">
        <div className="max-w-7xl mx-auto space-y-6">
          {/* Top Navigation Link */}
          <div>
            <Link
              href="/review-queue"
              className="inline-flex items-center gap-1.5 text-xs font-semibold text-[#0D7A78] hover:text-[#096462] transition-colors"
            >
              <span aria-hidden="true">←</span>
              <span>Back to review queue</span>
            </Link>
          </div>

          {loading ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-16 text-center shadow-2xs">
              <div className="flex items-center justify-center gap-2 text-xs text-slate-500">
                <div className="w-4 h-4 border-2 border-[#0D7A78] border-t-transparent rounded-full animate-spin" />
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
                  className="inline-flex items-center justify-center px-5 py-2.5 rounded-xl bg-[#0D7A78] hover:bg-[#096462] text-white text-xs font-semibold transition-colors"
                >
                  Back to review queue
                </Link>
              </div>
            </div>
          ) : approvalResult ? (
            /* Post-Approval Confirmation State (36/Interface states.png) */
            <div className="bg-white rounded-2xl border border-slate-200/80 p-8 sm:p-12 max-w-xl mx-auto text-center shadow-2xs space-y-5">
              <div className="inline-flex items-center px-3 py-1 rounded-full text-xs font-semibold bg-emerald-100 text-emerald-800">
                Approved
              </div>

              <div>
                <h1 className="text-2xl font-bold tracking-tight text-slate-900">
                  Document approved
                </h1>
                <p className="text-sm text-slate-600 mt-2 leading-relaxed">
                  {approvalResult.isFinalApproval
                    ? "Final approval complete. This document is now Approved."
                    : "Sent to the next reviewer. Your decision is saved in the audit history."}
                </p>
              </div>

              {!approvalResult.isFinalApproval && approvalResult.nextStep && (
                <div className="rounded-xl border border-slate-200 bg-[#f8fafb] px-4 py-3 text-xs text-slate-700">
                  <span className="font-semibold text-slate-900">Next stage:</span>{" "}
                  Step {approvalResult.nextStep.stepNumber} of {approvalResult.nextStep.totalSteps} ·{" "}
                  {approvalResult.nextStep.stepName} ({approvalResult.nextStep.reviewerName})
                </div>
              )}

              {approvalResult.isFinalApproval && approvalResult.caseCompleted && (
                <div className="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-xs font-medium text-emerald-800">
                  All required documents for {task.caseCode} are now approved. The onboarding case has been marked Completed.
                </div>
              )}

              <div className="pt-2">
                <Link
                  href="/review-queue"
                  className="inline-flex items-center justify-center px-6 py-2.5 rounded-xl bg-[#0D7A78] hover:bg-[#096462] text-white text-xs font-semibold transition-colors shadow-sm"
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

                {task.documentId && (
                  <DocumentDownloadButton
                    key={task.approvalStepId}
                    caseId={task.caseId}
                    documentId={task.documentId}
                    fileName={task.fileName}
                    version={task.versionNumber}
                  />
                )}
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
                      {task.documentId && (
                        <DocumentVersionHistory
                          caseId={task.caseId}
                          documentId={task.documentId}
                          currentVersionNumber={task.versionNumber}
                          variant="light"
                        />
                      )}
                    </div>
                  </div>

                  <div className="p-6">
                    <div className="rounded-2xl border border-dashed border-slate-200 bg-[#f8fafb] min-h-[380px] flex flex-col items-center justify-center p-8 text-center">
                      <div className="w-14 h-14 rounded-2xl bg-white border border-slate-200 shadow-2xs flex items-center justify-center text-[#0D7A78] mb-4">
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
                      <p className="text-xs text-slate-500 mt-3 max-w-sm">
                        Use the Download button above to inspect the submitted document file directly.
                      </p>
                    </div>
                  </div>
                </section>

                {/* Right Column: Decision Panel (19/Review document.png) */}
                <aside className="lg:col-span-5 bg-white rounded-2xl border border-slate-200/80 p-6 shadow-2xs space-y-5">
                  <div className="flex items-center justify-between gap-3">
                    <StatusBadge status={task.status} />
                    <span
                      className={`text-xs font-semibold ${
                        task.isOverdue
                          ? "text-[#b45309]"
                          : isDueTodayUtc(task.dueDate)
                          ? "text-[#0D7A78]"
                          : "text-slate-500"
                      }`}
                    >
                      Due: {formatDueDateDisplay(task.dueDate)}
                    </span>
                  </div>

                  <div>
                    <h2 className="text-lg font-bold text-slate-900">{stepTitle}</h2>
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

                  {/* Review comment input */}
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
                      maxLength={2000}
                      value={reviewComment}
                      onChange={(e) => setReviewComment(e.target.value)}
                      disabled={isAlreadyApproved || isApproving}
                      placeholder="Add an optional approval note or instructions..."
                      className="w-full rounded-xl border border-slate-200 bg-white px-3.5 py-2.5 text-xs text-slate-800 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent disabled:bg-slate-50 disabled:text-slate-500"
                    />
                  </div>

                  {actionError && (
                    <div
                      role="alert"
                      className="rounded-xl border border-rose-200 bg-rose-50 px-3.5 py-3 text-xs font-medium text-rose-800 space-y-2"
                    >
                      <p>{actionError}</p>
                      {staleConflict && (
                        <Link
                          href="/review-queue"
                          className="inline-block font-semibold text-rose-900 underline"
                        >
                          Refresh review queue
                        </Link>
                      )}
                    </div>
                  )}

                  {/* Decision actions */}
                  <div className="space-y-2.5">
                    {!isAlreadyApproved && (
                      <button
                        type="button"
                        onClick={handleOpenConfirm}
                        disabled={isApproving}
                        className="w-full py-2.5 px-4 rounded-xl bg-[#0D7A78] hover:bg-[#096462] disabled:bg-[#0D7A78]/55 text-white text-xs font-semibold transition-colors cursor-pointer disabled:cursor-not-allowed flex items-center justify-center gap-2"
                      >
                        {isApproving && (
                          <span className="w-3.5 h-3.5 border-2 border-white border-t-transparent rounded-full animate-spin" />
                        )}
                        <span>{isApproving ? "Approving..." : "Approve document"}</span>
                      </button>
                    )}

                    {!isAlreadyApproved && (
                      <button
                        type="button"
                        disabled={isApproving}
                        onClick={() => {
                          if (isAlreadyApproved || isApproving) return;
                          const stepId = approvalStepId ?? "";
                          const trimmed = reviewComment.trim();
                          if (typeof window !== "undefined" && stepId) {
                            if (trimmed) {
                              sessionStorage.setItem(
                                `onboardflow_return_draft_${stepId}`,
                                trimmed
                              );
                            } else {
                              sessionStorage.removeItem(
                                `onboardflow_return_draft_${stepId}`
                              );
                            }
                          }
                          router.push(
                            `/review-queue/${encodeURIComponent(stepId)}/return`
                          );
                        }}
                        className="w-full py-2.5 px-4 rounded-xl border border-slate-300 bg-white hover:bg-slate-50 disabled:opacity-50 text-slate-800 text-xs font-semibold transition-colors cursor-pointer disabled:cursor-not-allowed"
                      >
                        Return for correction
                      </button>
                    )}

                    {/* Dynamic next-step routing context */}
                    <p className="text-[11px] text-slate-500 text-center pt-1">
                      {isFinalStep
                        ? "Final approval marks this document as Approved."
                        : `Approval routes this version to ${task.nextStepName || "the next reviewer"}.`}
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

          {isConfirmOpen && task && (
            <div
              role="dialog"
              aria-modal="true"
              aria-labelledby="confirm-approval-title"
              className="fixed inset-0 z-50 bg-slate-950/60 backdrop-blur-xs flex items-center justify-center p-4"
            >
              <div className="bg-white w-full max-w-md rounded-2xl shadow-2xl border border-slate-200 overflow-hidden">
                <div className="px-6 py-5 bg-[#0d272d] text-white">
                  <h2 id="confirm-approval-title" className="text-base font-bold text-white">
                    Confirm Document Approval
                  </h2>
                </div>
                <div className="p-6 space-y-5">
                  <p className="text-sm text-slate-600 leading-relaxed">
                    {isFinalStep
                      ? `Confirm final approval for "${task.checklistItemName}"? This will mark the document as Approved.`
                      : `Confirm "${stepTitle}" for "${task.checklistItemName}"? This version will route automatically to ${task.nextStepName || "the next reviewer"}.`}
                  </p>
                  <div className="flex items-center justify-end gap-3">
                    <button
                      type="button"
                      onClick={handleCancelConfirm}
                      disabled={isApproving}
                      className="px-4 py-2 rounded-xl border border-slate-200 bg-white hover:bg-slate-50 text-xs font-semibold text-slate-700 transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed"
                    >
                      Cancel
                    </button>
                    <button
                      type="button"
                      onClick={handleConfirmApproval}
                      disabled={isApproving}
                      className="px-4 py-2 rounded-xl bg-[#0D7A78] hover:bg-[#096462] disabled:bg-[#0D7A78]/55 text-white text-xs font-semibold transition-colors cursor-pointer disabled:cursor-not-allowed flex items-center gap-2"
                    >
                      {isApproving && (
                        <span className="w-3.5 h-3.5 border-2 border-white border-t-transparent rounded-full animate-spin" />
                      )}
                      <span>{isApproving ? "Approving..." : "Confirm Approval"}</span>
                    </button>
                  </div>
                </div>
              </div>
            </div>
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
