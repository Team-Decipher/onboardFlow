"use client";

import React, { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { getReviewTaskDetail, rejectApprovalStep } from "@/features/approvals/api";
import { ReviewTaskDetail } from "@/features/approvals/types";

const MAX_LENGTH = 2000;
const STALE_TASK_FALLBACK =
  "This review task is no longer available or assigned to you. Refresh your queue.";

export function ReturnForCorrectionView() {
  const params = useParams<{ approvalStepId: string }>();
  const router = useRouter();
  const approvalStepId = params?.approvalStepId ?? "";
  const draftStorageKey = approvalStepId
    ? `onboardflow_return_draft_${approvalStepId}`
    : "";

  const [task, setTask] = useState<ReviewTaskDetail | null>(null);
  const [reason, setReason] = useState("");
  const [instructions, setInstructions] = useState(() => {
    if (typeof window === "undefined" || !approvalStepId) return "";
    return (
      sessionStorage.getItem(`onboardflow_return_draft_${approvalStepId}`) ??
      sessionStorage.getItem(`onboardflow_reject_draft_${approvalStepId}`) ??
      ""
    );
  });
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [staleConflict, setStaleConflict] = useState(false);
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
        } else {
          setLoadError(response.message || STALE_TASK_FALLBACK);
        }
      } catch {
        if (active) {
          setLoadError("Unable to reach the server. Try returning to your queue.");
        }
      } finally {
        if (active) {
          setLoading(false);
        }
      }
    };

    void loadTask();
    return () => {
      active = false;
    };
  }, [approvalStepId]);

  const handleSubmit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!task || submitting || submitInFlightRef.current) return;

    const trimmedReason = reason.trim();
    const trimmedInstructions = instructions.trim();

    if (!trimmedReason) {
      setSubmitError("Reason is required before returning this document for correction.");
      return;
    }

    if (trimmedReason.length > MAX_LENGTH || trimmedInstructions.length > MAX_LENGTH) {
      setSubmitError(`Reason and instructions cannot exceed ${MAX_LENGTH} characters.`);
      return;
    }

    setSubmitting(true);
    submitInFlightRef.current = true;
    setSubmitError(null);
    setStaleConflict(false);

    try {
      const response = await rejectApprovalStep(
        task.approvalStepId,
        trimmedReason,
        trimmedInstructions || undefined
      );

      if (response.ok && response.data) {
        if (typeof window !== "undefined") {
          if (draftStorageKey) {
            sessionStorage.removeItem(draftStorageKey);
          }
          sessionStorage.removeItem(`onboardflow_reject_draft_${approvalStepId}`);
          sessionStorage.setItem(
            "onboardflow_queue_flash",
            `Returned "${task.checklistItemName}" for correction (${response.data.itemStatus}). Approval chain halted at Step ${response.data.stoppedAtStep}.`
          );
        }
        router.push("/review-queue");
        return;
      }

      if (response.status === 409) {
        setStaleConflict(true);
      }
      setSubmitError(
        response.message ||
          "Unable to return this document for correction. Please try again."
      );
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
            className="inline-flex items-center gap-1.5 text-xs font-semibold text-[#0D7A78] hover:text-[#096462]"
          >
            <span aria-hidden="true">←</span> Keep reviewing
          </Link>

          {loading ? (
            <div className="rounded-2xl bg-white border border-slate-200 p-10 text-center text-xs text-slate-500">
              Loading document review details...
            </div>
          ) : loadError || !task ? (
            <div className="rounded-2xl bg-white border border-slate-200 p-8 space-y-4">
              <h1 className="text-lg font-bold text-slate-900">
                Review task unavailable
              </h1>
              <p className="text-xs text-slate-600">
                {loadError || STALE_TASK_FALLBACK}
              </p>
              <Link
                href="/review-queue"
                className="inline-block rounded-xl bg-[#0D7A78] hover:bg-[#096462] px-4 py-2.5 text-xs font-semibold text-white"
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
                  {task.checklistItemName} / {task.clientOrganisationName}
                </p>
              </header>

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
                    {task.stepName || task.stageName} · Assigned to{" "}
                    {task.assignedReviewerName}. Returning halts any remaining approval steps.
                  </p>
                </div>

                <div>
                  <div className="mb-1.5 flex items-center justify-between">
                    <label
                      htmlFor="correction-reason"
                      className="text-xs font-semibold text-slate-800"
                    >
                      Reason <span className="text-rose-700">*</span>
                    </label>
                    <span className="text-[11px] text-slate-400">
                      {reason.length}/{MAX_LENGTH}
                    </span>
                  </div>
                  <input
                    id="correction-reason"
                    type="text"
                    required
                    maxLength={MAX_LENGTH}
                    value={reason}
                    onChange={(event) => {
                      setReason(event.target.value);
                      if (event.target.value.trim()) {
                        setSubmitError(null);
                      }
                    }}
                    placeholder="e.g. Missing signatory date or illegible page 2"
                    className="w-full rounded-xl border border-slate-300 bg-white px-3.5 py-2.5 text-xs text-slate-900 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent"
                  />
                </div>

                <div>
                  <div className="mb-1.5 flex items-center justify-between">
                    <label
                      htmlFor="correction-instructions"
                      className="text-xs font-semibold text-slate-800"
                    >
                      Detailed instructions <span className="text-slate-400 font-normal">(optional)</span>
                    </label>
                    <span className="text-[11px] text-slate-400">
                      {instructions.length}/{MAX_LENGTH}
                    </span>
                  </div>
                  <textarea
                    id="correction-instructions"
                    rows={4}
                    maxLength={MAX_LENGTH}
                    value={instructions}
                    onChange={(event) => setInstructions(event.target.value)}
                    placeholder="Provide any additional guidance for the client when preparing the replacement upload..."
                    className="w-full rounded-xl border border-slate-300 bg-white px-3.5 py-2.5 text-xs text-slate-900 placeholder-slate-400 focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent"
                  />
                </div>

                <div className="rounded-xl border border-amber-300 bg-amber-50 px-4 py-3 text-xs leading-relaxed text-amber-900">
                  <p className="font-semibold">A comment is required</p>
                  <p className="mt-1">
                    The client will receive a notification. The document will be marked Needs correction.
                  </p>
                </div>

                {submitError && (
                  <div
                    role="alert"
                    className="rounded-xl bg-rose-50 border border-rose-300 px-4 py-3 text-xs font-medium text-rose-800 space-y-2"
                  >
                    <p>{submitError}</p>
                    {staleConflict && (
                      <Link
                        href="/review-queue"
                        className="inline-block font-semibold text-rose-900 underline"
                      >
                        Back to review queue
                      </Link>
                    )}
                  </div>
                )}

                <div className="flex flex-wrap items-center justify-end gap-3 pt-1">
                  <button
                    type="button"
                    disabled={submitting}
                    onClick={() =>
                      router.push(
                        `/review-queue/${encodeURIComponent(approvalStepId)}`
                      )
                    }
                    className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-xs font-semibold text-slate-800 hover:bg-slate-50 disabled:opacity-50 cursor-pointer"
                  >
                    Keep reviewing
                  </button>
                  <button
                    type="submit"
                    disabled={submitting}
                    className="rounded-xl bg-[#0D7A78] hover:bg-[#096462] px-5 py-2.5 text-xs font-semibold text-white disabled:opacity-50 cursor-pointer"
                  >
                    {submitting ? "Returning..." : "Return for correction"}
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
