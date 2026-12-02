"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import {
  getReviewTaskDetail,
  rejectReviewTask,
} from "@/features/approvals/api";
import { ReviewTaskDetail } from "@/features/approvals/types";

const STALE_TASK_FALLBACK =
  "This review task is no longer available or assigned to you. Refresh your queue.";

const MAX_REJECTION_COMMENT_LENGTH = 2000;

function RejectDocumentContent() {
  const params = useParams<{ approvalStepId: string }>();
  const router = useRouter();
  const approvalStepId = params?.approvalStepId ?? "";
  const draftStorageKey = approvalStepId
    ? `onboardflow_reject_draft_${approvalStepId}`
    : "";

  const [task, setTask] = useState<ReviewTaskDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [errorStatus, setErrorStatus] = useState<number | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [rejectionComment, setRejectionComment] = useState(() => {
    if (typeof window === "undefined" || !approvalStepId) return "";
    return sessionStorage.getItem(`onboardflow_reject_draft_${approvalStepId}`) ?? "";
  });
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    if (!approvalStepId) return;

    let ignore = false;

    const loadTask = async () => {
      try {
        const res = await getReviewTaskDetail(approvalStepId);
        if (ignore) return;

        if (res.ok && res.data) {
          setTask(res.data);
          setErrorStatus(null);
          setLoadError(null);
        } else {
          setTask(null);
          setErrorStatus(res.status);
          setLoadError(res.message || STALE_TASK_FALLBACK);
        }
      } catch {
        if (!ignore) {
          setTask(null);
          setErrorStatus(500);
          setLoadError(
            "Unable to reach the server. Try returning to your queue."
          );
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

  const handleRejectSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!task) return;

    const trimmed = rejectionComment.trim();
    if (!trimmed) {
      setSubmitError(
        "A rejection comment is required. Empty comments are refused."
      );
      return;
    }

    if (trimmed.length > MAX_REJECTION_COMMENT_LENGTH) {
      setSubmitError(
        `Rejection comment cannot exceed ${MAX_REJECTION_COMMENT_LENGTH} characters.`
      );
      return;
    }

    setSubmitting(true);
    setSubmitError(null);

    try {
      const targetId = task.documentId || task.approvalStepId;
      const res = await rejectReviewTask(
        targetId,
        trimmed,
        task.approvalStepId
      );

      if (res.ok) {
        if (typeof window !== "undefined" && draftStorageKey) {
          sessionStorage.removeItem(draftStorageKey);
        }
        router.push("/review-queue");
        return;
      }

      setSubmitError(
        res.message || "Unable to reject this document. Please try again."
      );
    } catch {
      setSubmitError(
        "Unable to reach the server while rejecting the document."
      );
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <RoleGuard allowedRoles={["Reviewer"]}>
      <WorkspaceLayout breadcrumb="Reject document">
        <div className="max-w-7xl mx-auto space-y-6">
          {loading ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-16 text-center shadow-2xs">
              <div className="flex items-center justify-center gap-2 text-xs text-slate-500">
                <div className="w-4 h-4 border-2 border-[#0b7c74] border-t-transparent rounded-full animate-spin" />
                <span>Loading document review details...</span>
              </div>
            </div>
          ) : loadError || !task ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-10 text-center max-w-xl mx-auto shadow-2xs">
              <h1 className="text-lg font-bold text-slate-900">
                {errorStatus === 403
                  ? "Review task not assigned to you"
                  : "Review task unavailable"}
              </h1>
              <p className="text-xs text-slate-600 mt-2 leading-relaxed">
                {loadError || STALE_TASK_FALLBACK}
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
              {/* Header */}
              <div>
                <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900">
                  Reject document
                </h1>
                <p className="text-sm text-slate-500 mt-1">
                  {task.checklistItemName} / {task.clientOrganisationName} /{" "}
                  {task.caseCode}
                </p>
              </div>

              {/* Confirmation Card */}
              <form
                onSubmit={handleRejectSubmit}
                noValidate
                className="bg-white rounded-2xl border border-slate-200/80 p-6 sm:p-8 shadow-2xs max-w-2xl space-y-5"
              >
                <div>
                  <h2 className="text-xl font-bold text-slate-900">
                    Reject this document?
                  </h2>
                  <p className="text-xs text-slate-500 mt-1.5 leading-relaxed">
                    Step {task.stepNumber} of {task.totalSteps} &middot;{" "}
                    {task.stageName} &middot; Assigned to{" "}
                    {task.assignedReviewerName}. Rejecting requires a comment;
                    only the assigned reviewer can reject.
                  </p>
                </div>

                {/* Required Comment Input */}
                <div>
                  <div className="flex items-center justify-between mb-2">
                    <label
                      htmlFor="rejection-comment"
                      className="block text-xs font-semibold text-slate-800"
                    >
                      Rejection comment <span className="text-[#b9382c]">*</span>
                    </label>
                    <span className="text-[11px] text-slate-400">
                      {rejectionComment.length}/{MAX_REJECTION_COMMENT_LENGTH}
                    </span>
                  </div>
                  <textarea
                    id="rejection-comment"
                    rows={3}
                    required
                    maxLength={MAX_REJECTION_COMMENT_LENGTH}
                    value={rejectionComment}
                    onChange={(e) => {
                      setRejectionComment(e.target.value);
                      if (submitError && e.target.value.trim().length > 0) {
                        setSubmitError(null);
                      }
                    }}
                    placeholder="Authorised signatory signature and date are missing on page 4."
                    className="w-full rounded-xl border border-slate-300 bg-white px-3.5 py-2.5 text-sm text-slate-900 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#b9382c] focus:border-transparent"
                  />
                </div>

                {/* Neutral Guidance Box */}
                <div className="rounded-xl bg-[#f1f5f7] border border-slate-200/70 px-4 py-3 text-xs text-slate-600 leading-relaxed">
                  This document cannot be approved as submitted. Please specify
                  what must be fixed (for example, a missing authorised
                  signatory signature, date, or company stamp).
                </div>

                {/* Soft Red Notice Box */}
                <div className="rounded-xl bg-[#fef2f2] border border-red-200/80 px-4 py-3 text-xs leading-relaxed">
                  <p className="font-semibold text-[#b9382c]">
                    A comment is required &mdash; empty comments are refused
                  </p>
                  <p className="text-slate-700 mt-1">
                    Saves the step as Rejected with your name, timestamp, and
                    comment. Sets the checklist item to Rejected and makes the
                    comment visible to staff and the client.
                  </p>
                </div>

                {/* Validation / API Error Alert */}
                {submitError && (
                  <div
                    role="alert"
                    className="rounded-xl bg-red-50 border border-red-300 px-4 py-3 text-xs font-medium text-red-800"
                  >
                    {submitError}
                  </div>
                )}

                {/* Action Buttons */}
                <div className="flex flex-wrap items-center gap-3 pt-1">
                  <button
                    type="button"
                    disabled={submitting}
                    onClick={() => {
                      if (typeof window !== "undefined" && draftStorageKey) {
                        sessionStorage.removeItem(draftStorageKey);
                      }
                      router.push(
                        `/review-queue/${encodeURIComponent(approvalStepId)}`
                      );
                    }}
                    className="px-4 py-2.5 rounded-xl border border-slate-300 bg-[#e8ecef] hover:bg-slate-200 text-slate-800 text-xs font-semibold transition-colors disabled:opacity-50 cursor-pointer"
                  >
                    Keep reviewing
                  </button>
                  <button
                    type="submit"
                    disabled={submitting}
                    className="px-5 py-2.5 rounded-xl bg-[#b9382c] hover:bg-[#a12f24] text-white text-xs font-semibold transition-colors disabled:opacity-50 cursor-pointer"
                  >
                    {submitting ? "Rejecting..." : "Reject document"}
                  </button>
                </div>
              </form>
            </>
          )}
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}

export default function RejectDocumentPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f3f6f7] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
          Loading reject document form...
        </div>
      }
    >
      <RejectDocumentContent />
    </Suspense>
  );
}
