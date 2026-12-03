"use client";

import React, { Suspense, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import {
  getReviewTaskDetail,
  returnReviewTaskForCorrection,
} from "@/features/approvals/api";
import { ReviewTaskDetail, ReturnForCorrectionResponse } from "@/features/approvals/types";

const MAX_REASON_LENGTH = 2000;
const STALE_TASK_FALLBACK =
  "This review task is no longer available or assigned to you. Refresh your queue.";

function ReturnForCorrectionContent() {
  const params = useParams<{ approvalStepId: string }>();
  const router = useRouter();
  const approvalStepId = params?.approvalStepId ?? "";
  const draftStorageKey = approvalStepId
    ? `onboardflow_return_draft_${approvalStepId}`
    : "";
  const [task, setTask] = useState<ReviewTaskDetail | null>(null);
  const [reason, setReason] = useState("");
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [result, setResult] = useState<ReturnForCorrectionResponse | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const submitInFlightRef = useRef(false);

  useEffect(() => {
    if (!approvalStepId) return;
    let active = true;

    const loadTask = async () => {
      try {
        const response = await getReviewTaskDetail(approvalStepId);
        if (!active) return;
        if (response.ok && response.data) {
          setTask(response.data);
          setLoadError(null);
          if (typeof window !== "undefined" && draftStorageKey) {
            setReason(
              sessionStorage.getItem(draftStorageKey) ??
                sessionStorage.getItem(
                  `onboardflow_reject_draft_${approvalStepId}`
                ) ??
                ""
            );
          }
        } else {
          setLoadError(response.message || STALE_TASK_FALLBACK);
        }
      } catch {
        if (active) {
          setLoadError("Unable to reach the server. Try returning to your queue.");
        }
      } finally {
        if (active) setLoading(false);
      }
    };

    void loadTask();
    return () => {
      active = false;
    };
  }, [approvalStepId, draftStorageKey]);

  const handleSubmit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!task || submitting || result || submitInFlightRef.current) return;

    const trimmedReason = reason.trim();
    if (!trimmedReason) {
      setSubmitError("A reason is required before returning this document.");
      return;
    }
    if (trimmedReason.length > MAX_REASON_LENGTH) {
      setSubmitError(`Reason cannot exceed ${MAX_REASON_LENGTH} characters.`);
      return;
    }

    setSubmitting(true);
    submitInFlightRef.current = true;
    setSubmitError(null);
    try {
      const targetId = task.documentId || task.approvalStepId;
      const response = await returnReviewTaskForCorrection(
        targetId,
        trimmedReason,
        task.approvalStepId
      );
      if (response.ok && response.data) {
        setResult(response.data);
        if (typeof window !== "undefined" && draftStorageKey) {
          sessionStorage.removeItem(draftStorageKey);
          sessionStorage.removeItem(
            `onboardflow_reject_draft_${approvalStepId}`
          );
        }
      } else {
        setSubmitError(
          response.message ||
            "Unable to return this document for correction. Please try again."
        );
      }
    } catch {
      setSubmitError(
        "Unable to reach the server while returning the document for correction."
      );
    } finally {
      submitInFlightRef.current = false;
      setSubmitting(false);
    }
  };

  return (
    <RoleGuard allowedRoles={["Reviewer"]}>
      <WorkspaceLayout breadcrumb="Return for correction">
        <div className="max-w-3xl mx-auto space-y-5">
          <Link
            href={`/review-queue/${encodeURIComponent(approvalStepId)}`}
            className="inline-flex items-center gap-1.5 text-xs font-semibold text-[#0b7c74] hover:text-[#096b64]"
          >
            <span aria-hidden="true">←</span> Keep reviewing
          </Link>

          {loading ? (
            <div className="rounded-2xl bg-white border border-slate-200 p-10 text-center text-sm text-slate-500">
              Loading document review details...
            </div>
          ) : loadError || !task ? (
            <div className="rounded-2xl bg-white border border-slate-200 p-8">
              <h1 className="text-lg font-bold text-slate-900">
                Review task unavailable
              </h1>
              <p className="mt-2 text-sm text-slate-600">
                {loadError || STALE_TASK_FALLBACK}
              </p>
              <Link
                href="/review-queue"
                className="mt-5 inline-block rounded-xl bg-[#0b7c74] px-4 py-2.5 text-xs font-semibold text-white"
              >
                Back to review queue
              </Link>
            </div>
          ) : (
            <>
              <header>
                <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900">
                  Return for correction
                </h1>
                <p className="mt-1 text-sm text-slate-500">
                  {task.checklistItemName} / {task.clientOrganisationName} /{" "}
                  {task.caseCode}
                </p>
              </header>

              {result ? (
                <section className="rounded-2xl bg-white border border-slate-200 p-6 sm:p-8 space-y-4">
                  <div
                    role="status"
                    className="rounded-xl bg-emerald-50 border border-emerald-200 px-4 py-3 text-sm text-emerald-900"
                  >
                    <p className="font-semibold">
                      Document returned for correction
                    </p>
                    <p className="mt-1">
                      The checklist item is now {result.checklistItemStatus}.
                    </p>
                  </div>
                  <p className="text-sm text-slate-700">
                    <span className="font-semibold">Reason:</span> {result.reason}
                  </p>
                  <button
                    type="button"
                    onClick={() => router.push("/review-queue")}
                    className="rounded-xl bg-[#0b7c74] px-4 py-2.5 text-xs font-semibold text-white hover:bg-[#096b64]"
                  >
                    Back to review queue
                  </button>
                </section>
              ) : (
                <form
                  onSubmit={handleSubmit}
                  noValidate
                  className="rounded-2xl bg-white border border-slate-200 p-6 sm:p-8 shadow-2xs space-y-5"
                >
                  <div>
                    <h2 className="text-xl font-bold text-slate-900">
                      Return this document?
                    </h2>
                    <p className="mt-1.5 text-xs leading-relaxed text-slate-600">
                      Step {task.stepNumber} of {task.totalSteps} ·{" "}
                      {task.stageName} · Assigned to {task.assignedReviewerName}.
                      A reason is required for the client to correct the document.
                    </p>
                  </div>

                  <div>
                    <div className="mb-2 flex items-center justify-between">
                      <label
                        htmlFor="correction-reason"
                        className="text-xs font-semibold text-slate-800"
                      >
                        Reason <span className="text-rose-700">*</span>
                      </label>
                      <span className="text-[11px] text-slate-400">
                        {reason.length}/{MAX_REASON_LENGTH}
                      </span>
                    </div>
                    <textarea
                      id="correction-reason"
                      rows={4}
                      required
                      maxLength={MAX_REASON_LENGTH}
                      value={reason}
                      onChange={(event) => {
                        setReason(event.target.value);
                        if (event.target.value.trim()) setSubmitError(null);
                      }}
                      placeholder="Explain what needs to be corrected."
                      className="w-full rounded-xl border border-slate-300 bg-white px-3.5 py-2.5 text-sm text-slate-900 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-amber-500 focus:border-transparent"
                    />
                  </div>

                  <div className="rounded-xl border border-amber-300 bg-amber-50 px-4 py-3 text-xs leading-relaxed text-amber-900">
                    <p className="font-semibold">
                      A comment is required
                    </p>
                    <p className="mt-1">
                      The document will be marked Needs correction. The client can
                      then upload a corrected version; the rejected file and review
                      comment are preserved.
                    </p>
                  </div>

                  {submitError && (
                    <div
                      role="alert"
                      className="rounded-xl bg-red-50 border border-red-300 px-4 py-3 text-xs font-medium text-red-800"
                    >
                      {submitError}
                    </div>
                  )}

                  <div className="flex flex-wrap items-center gap-3 pt-1">
                    <button
                      type="button"
                      disabled={submitting}
                      onClick={() =>
                        router.push(
                          `/review-queue/${encodeURIComponent(approvalStepId)}`
                        )
                      }
                      className="rounded-xl border border-slate-300 bg-slate-100 px-4 py-2.5 text-xs font-semibold text-slate-800 hover:bg-slate-200 disabled:opacity-50"
                    >
                      Keep reviewing
                    </button>
                    <button
                      type="submit"
                      disabled={submitting}
                      className="rounded-xl bg-[#0b7c74] px-5 py-2.5 text-xs font-semibold text-white hover:bg-[#096b64] disabled:opacity-50"
                    >
                      {submitting ? "Returning..." : "Return for correction"}
                    </button>
                  </div>
                </form>
              )}
            </>
          )}
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}

export default function ReturnForCorrectionPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f3f6f7] flex items-center justify-center p-8 text-xs text-slate-500">
          Loading return-for-correction form...
        </div>
      }
    >
      <ReturnForCorrectionContent />
    </Suspense>
  );
}
