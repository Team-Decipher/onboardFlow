"use client";

import React, { useEffect, useMemo, useRef, useState } from "react";
import Link from "next/link";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import {
  getChecklistItemApprovalWorkflow,
  getChecklistTemplateItems,
  getChecklistTemplates,
  updateChecklistItemApprovalWorkflow,
} from "@/features/approvals/api";
import {
  ChecklistItemApprovalStep,
  ChecklistTemplateItemSummary,
  ChecklistTemplateSummary,
  EligibleReviewer,
} from "@/features/approvals/types";

interface EditableStep {
  localKey: string;
  sequenceOrder: number;
  stepName: string;
  reviewerId: string;
  reviewerName: string;
  dueInDays: number;
}

interface ApprovalWorkflowEditorProps {
  initialChecklistId?: string;
  initialItemId?: string;
}

function toEditableSteps(steps: ChecklistItemApprovalStep[]): EditableStep[] {
  return [...steps]
    .sort((a, b) => a.sequenceOrder - b.sequenceOrder)
    .map((s, idx) => ({
      localKey: s.id && s.id !== "00000000-0000-0000-0000-000000000000" ? s.id : `step-${idx + 1}-${s.reviewerId}`,
      sequenceOrder: idx + 1,
      stepName: s.stepName,
      reviewerId: s.reviewerId,
      reviewerName: s.reviewerName,
      dueInDays: s.dueInDays > 0 ? s.dueInDays : 2,
    }));
}

export function ApprovalWorkflowEditor({
  initialChecklistId,
  initialItemId,
}: ApprovalWorkflowEditorProps) {
  const isDirectItemRoute = Boolean(initialChecklistId && initialItemId);

  const [templates, setTemplates] = useState<ChecklistTemplateSummary[]>([]);
  const [templateItems, setTemplateItems] = useState<ChecklistTemplateItemSummary[]>([]);
  const [selectedChecklistId, setSelectedChecklistId] = useState<string>(initialChecklistId ?? "");
  const [selectedItemId, setSelectedItemId] = useState<string>(initialItemId ?? "");

  const [documentName, setDocumentName] = useState<string>("");
  const [checklistName, setChecklistName] = useState<string>("");
  const [steps, setSteps] = useState<EditableStep[]>([]);
  const [eligibleReviewers, setEligibleReviewers] = useState<EligibleReviewer[]>([]);
  const [editingKey, setEditingKey] = useState<string | null>(null);

  const [loadingSelectors, setLoadingSelectors] = useState<boolean>(!isDirectItemRoute);
  const [loadingWorkflow, setLoadingWorkflow] = useState<boolean>(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [saving, setSaving] = useState<boolean>(false);
  const [validationError, setValidationError] = useState<string | null>(null);
  const [saveSuccess, setSaveSuccess] = useState<string | null>(null);

  const workflowReqIdRef = useRef(0);

  const fetchWorkflowForItem = async (
    checklistId: string,
    itemId: string,
    isEffectCancelled?: () => boolean
  ) => {
    const reqId = ++workflowReqIdRef.current;
    try {
      const res = await getChecklistItemApprovalWorkflow(checklistId, itemId);
      if (isEffectCancelled?.() || reqId !== workflowReqIdRef.current) return;

      if (res.ok && res.data) {
        setDocumentName(res.data.documentName);
        setChecklistName(res.data.checklistName);
        setEligibleReviewers(res.data.eligibleReviewers);
        setSteps(toEditableSteps(res.data.steps));
        setLoadError(null);
      } else {
        setDocumentName("");
        setChecklistName("");
        setSteps([]);
        setLoadError(
          res.status === 404
            ? "The selected checklist item could not be found."
            : res.message || "Unable to load approval workflow details."
        );
      }
    } catch {
      if (!isEffectCancelled?.() && reqId === workflowReqIdRef.current) {
        setLoadError("Unable to reach the server while loading the approval workflow.");
      }
    } finally {
      if (!isEffectCancelled?.() && reqId === workflowReqIdRef.current) {
        setLoadingWorkflow(false);
      }
    }
  };

  // Initial load & back/forward cache re-entry (single coordinated async flow)
  useEffect(() => {
    let ignore = false;
    const isCancelled = () => ignore;

    async function init() {
      try {
        if (isDirectItemRoute && initialChecklistId && initialItemId) {
          await fetchWorkflowForItem(initialChecklistId, initialItemId, isCancelled);
          return;
        }

        const res = await getChecklistTemplates();
        if (ignore) return;

        if (!res.ok || !res.data) {
          setLoadError(res.message || "Unable to load checklist templates.");
          return;
        }

        setTemplates(res.data);
        if (res.data.length === 0) {
          return;
        }

        const firstTemplateId = res.data[0].id;
        setSelectedChecklistId(firstTemplateId);

        const itemsRes = await getChecklistTemplateItems(firstTemplateId);
        if (ignore) return;

        if (!itemsRes.ok || !itemsRes.data) {
          setLoadError(itemsRes.message || "Unable to load checklist items.");
          return;
        }

        setTemplateItems(itemsRes.data);
        if (itemsRes.data.length === 0) {
          setSelectedItemId("");
          return;
        }

        const firstItemId = itemsRes.data[0].id;
        setSelectedItemId(firstItemId);
        setLoadingSelectors(false);
        await fetchWorkflowForItem(firstTemplateId, firstItemId, isCancelled);
      } catch {
        if (!ignore) {
          setLoadError("Unable to reach the server while loading checklist templates.");
        }
      } finally {
        if (!ignore) {
          setLoadingSelectors(false);
          setLoadingWorkflow(false);
        }
      }
    }

    void init();
    return () => {
      ignore = true;
    };
  }, [isDirectItemRoute, initialChecklistId, initialItemId]);

  const handleTemplateChange = async (newChecklistId: string) => {
    workflowReqIdRef.current++;
    setSelectedChecklistId(newChecklistId);
    setSelectedItemId("");
    setTemplateItems([]);
    setSteps([]);
    setDocumentName("");
    setValidationError(null);
    setSaveSuccess(null);
    setLoadError(null);
    setEditingKey(null);

    if (!newChecklistId) {
      setLoadingSelectors(false);
      setLoadingWorkflow(false);
      return;
    }

    setLoadingSelectors(true);
    setLoadingWorkflow(true);
    try {
      const itemsRes = await getChecklistTemplateItems(newChecklistId);
      if (itemsRes.ok && itemsRes.data) {
        setTemplateItems(itemsRes.data);
        if (itemsRes.data.length > 0) {
          const firstItemId = itemsRes.data[0].id;
          setSelectedItemId(firstItemId);
          setLoadingSelectors(false);
          await fetchWorkflowForItem(newChecklistId, firstItemId);
        } else {
          setLoadingWorkflow(false);
        }
      } else {
        setLoadError(itemsRes.message || "Unable to load checklist items.");
        setLoadingWorkflow(false);
      }
    } catch {
      setLoadError("Unable to reach the server while loading checklist items.");
      setLoadingWorkflow(false);
    } finally {
      setLoadingSelectors(false);
    }
  };

  const handleItemChange = (newItemId: string) => {
    setSelectedItemId(newItemId);
    setValidationError(null);
    setSaveSuccess(null);
    setLoadError(null);
    setEditingKey(null);
    if (newItemId && selectedChecklistId) {
      setLoadingWorkflow(true);
      void fetchWorkflowForItem(selectedChecklistId, newItemId);
    } else {
      workflowReqIdRef.current++;
      setLoadingWorkflow(false);
    }
  };

  const reviewerLookup = useMemo(() => {
    const map = new Map<string, EligibleReviewer>();
    for (const r of eligibleReviewers) {
      map.set(r.id, r);
    }
    return map;
  }, [eligibleReviewers]);

  const handleMoveStep = (index: number, direction: "up" | "down") => {
    const target = direction === "up" ? index - 1 : index + 1;
    if (target < 0 || target >= steps.length) return;

    const copy = [...steps];
    const current = copy[index];
    copy[index] = copy[target];
    copy[target] = current;

    setSteps(copy.map((s, idx) => ({ ...s, sequenceOrder: idx + 1 })));
    setValidationError(null);
    setSaveSuccess(null);
  };

  const handleRemoveStep = (localKey: string) => {
    const remaining = steps
      .filter((s) => s.localKey !== localKey)
      .map((s, idx) => ({ ...s, sequenceOrder: idx + 1 }));
    setSteps(remaining);
    if (editingKey === localKey) {
      setEditingKey(null);
    }
    setValidationError(null);
    setSaveSuccess(null);
  };

  const handleAddStep = () => {
    const nextOrder = steps.length + 1;
    const defaultReviewer = eligibleReviewers[0];
    const localKey = `new-${Date.now()}-${nextOrder}`;
    const suggestedName =
      nextOrder === 1
        ? "Legal review"
        : nextOrder === 2
        ? "Finance review"
        : nextOrder === 3
        ? "Final approval"
        : `Review step ${nextOrder}`;

    const newStep: EditableStep = {
      localKey,
      sequenceOrder: nextOrder,
      stepName: suggestedName,
      reviewerId: defaultReviewer?.id ?? "",
      reviewerName: defaultReviewer?.fullName ?? "",
      dueInDays: 2,
    };

    setSteps((prev) => [...prev, newStep]);
    setEditingKey(localKey);
    setValidationError(null);
    setSaveSuccess(null);
  };

  const handleStepFieldChange = (
    localKey: string,
    field: "stepName" | "reviewerId" | "dueInDays",
    value: string | number
  ) => {
    setSteps((prev) =>
      prev.map((step) => {
        if (step.localKey !== localKey) return step;
        if (field === "reviewerId") {
          const revId = String(value);
          const found = reviewerLookup.get(revId);
          return {
            ...step,
            reviewerId: revId,
            reviewerName: found?.fullName ?? "",
          };
        }
        if (field === "dueInDays") {
          return { ...step, dueInDays: Number(value) };
        }
        return { ...step, stepName: String(value) };
      })
    );
    setValidationError(null);
    setSaveSuccess(null);
  };

  const handleSaveWorkflow = async () => {
    if (!selectedChecklistId || !selectedItemId || saving) return;

    setValidationError(null);
    setSaveSuccess(null);

    if (steps.length === 0) {
      setValidationError("Add at least one approval step before saving the workflow.");
      return;
    }

    for (let i = 0; i < steps.length; i++) {
      const s = steps[i];
      if (!s.stepName.trim()) {
        setValidationError(`Step ${String(i + 1).padStart(2, "0")} requires a step name.`);
        setEditingKey(s.localKey);
        return;
      }
      if (!s.reviewerId) {
        setValidationError(`Step ${String(i + 1).padStart(2, "0")} requires an assigned reviewer.`);
        setEditingKey(s.localKey);
        return;
      }
      if (!Number.isFinite(s.dueInDays) || s.dueInDays < 1) {
        setValidationError(`Step ${String(i + 1).padStart(2, "0")} must allow at least 1 day.`);
        setEditingKey(s.localKey);
        return;
      }
    }

    setSaving(true);
    try {
      const payload = steps.map((s, idx) => ({
        sequenceOrder: idx + 1,
        stepName: s.stepName.trim(),
        reviewerId: s.reviewerId,
        dueInDays: Math.floor(s.dueInDays),
      }));

      const res = await updateChecklistItemApprovalWorkflow(
        selectedChecklistId,
        selectedItemId,
        payload
      );

      if (res.ok && res.data) {
        setSteps(toEditableSteps(res.data.steps));
        setEligibleReviewers(res.data.eligibleReviewers);
        setDocumentName(res.data.documentName);
        setChecklistName(res.data.checklistName);
        setEditingKey(null);
        setSaveSuccess(
          `Saved ${res.data.steps.length}-step approval workflow for "${res.data.documentName}".`
        );
      } else {
        const flattenedErrors = Array.isArray(res.errors)
          ? res.errors.join(" ")
          : res.errors
          ? Object.values(res.errors).flat().join(" ")
          : "";
        setValidationError(
          res.message || flattenedErrors || "Unable to save approval workflow. Check your steps and try again."
        );
      }
    } catch {
      setValidationError("Unable to reach the server while saving the approval workflow.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <RoleGuard allowedRoles={["Administrator"]}>
      <WorkspaceLayout breadcrumb="Approval workflow">
        <div className="max-w-6xl mx-auto space-y-6">
          {/* Back link when navigated from Checklist Builder */}
          {isDirectItemRoute && (
            <div className="flex items-center justify-between text-xs">
              <Link
                href={`/admin/checklist-templates/${encodeURIComponent(selectedChecklistId)}`}
                className="inline-flex items-center gap-1.5 font-semibold text-[#0D7A78] hover:text-[#096462] transition-colors"
              >
                <span aria-hidden="true">←</span>
                <span>Back to checklist builder</span>
              </Link>
              {checklistName && (
                <span className="text-slate-500 font-medium">{checklistName}</span>
              )}
            </div>
          )}

          {/* Header */}
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
            <div>
              <h1 className="text-2xl sm:text-3xl font-bold tracking-tight text-slate-900">
                Approval workflow
              </h1>
              <p className="text-sm text-slate-500 mt-1">
                {documentName
                  ? `Configure the review sequence for ${documentName}.`
                  : "Select a checklist template item to configure its sequential approval steps."}
              </p>
            </div>

            <button
              type="button"
              disabled={saving || loadingWorkflow || !selectedChecklistId || !selectedItemId}
              onClick={handleSaveWorkflow}
              className="inline-flex items-center justify-center gap-2 px-5 py-2.5 rounded-xl bg-[#0D7A78] hover:bg-[#096462] disabled:opacity-50 text-white text-xs font-semibold shadow-sm transition-colors cursor-pointer disabled:cursor-not-allowed shrink-0"
            >
              {saving && (
                <span className="w-3.5 h-3.5 border-2 border-white border-t-transparent rounded-full animate-spin" />
              )}
              <span>{saving ? "Saving workflow..." : "Save workflow"}</span>
            </button>
          </div>

          {/* Checklist Template & Item Picker (when accessed via sidebar) */}
          {!isDirectItemRoute && (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-5 shadow-2xs grid grid-cols-1 md:grid-cols-12 gap-4 items-end">
              <div className="md:col-span-5">
                <label
                  htmlFor="workflow-checklist-select"
                  className="block text-xs font-semibold text-slate-700 mb-1.5"
                >
                  Checklist template
                </label>
                <select
                  id="workflow-checklist-select"
                  value={selectedChecklistId}
                  disabled={loadingSelectors || templates.length === 0}
                  onChange={(e) => handleTemplateChange(e.target.value)}
                  className="w-full px-3.5 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                >
                  {templates.length === 0 ? (
                    <option value="">No checklist templates found</option>
                  ) : (
                    templates.map((t) => (
                      <option key={t.id} value={t.id}>
                        {t.name} ({t.version})
                      </option>
                    ))
                  )}
                </select>
              </div>

              <div className="md:col-span-5">
                <label
                  htmlFor="workflow-item-select"
                  className="block text-xs font-semibold text-slate-700 mb-1.5"
                >
                  Checklist item
                </label>
                <select
                  id="workflow-item-select"
                  value={selectedItemId}
                  disabled={loadingSelectors || templateItems.length === 0}
                  onChange={(e) => handleItemChange(e.target.value)}
                  className="w-full px-3.5 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                >
                  {templateItems.length === 0 ? (
                    <option value="">No checklist items in this template</option>
                  ) : (
                    templateItems.map((it) => (
                      <option key={it.id} value={it.id}>
                        {it.orderIndex}. {it.documentName}
                      </option>
                    ))
                  )}
                </select>
              </div>

              <div className="md:col-span-2 flex justify-end">
                {selectedChecklistId && (
                  <Link
                    href={`/admin/checklist-templates/${encodeURIComponent(selectedChecklistId)}`}
                    className="w-full text-center px-3 py-2 rounded-xl border border-slate-200 bg-slate-50 hover:bg-slate-100 text-xs font-semibold text-slate-700 transition-colors"
                  >
                    Open checklist
                  </Link>
                )}
              </div>
            </div>
          )}

          {/* Feedback Banners */}
          {saveSuccess && (
            <div
              role="status"
              className="rounded-2xl border border-emerald-200 bg-emerald-50 px-5 py-3.5 flex items-center justify-between gap-4 text-xs font-medium text-emerald-900"
            >
              <span>{saveSuccess}</span>
              <button
                type="button"
                onClick={() => setSaveSuccess(null)}
                className="text-emerald-700 hover:text-emerald-950 font-semibold"
              >
                Dismiss
              </button>
            </div>
          )}

          {(validationError || loadError) && (
            <div
              role="alert"
              className="rounded-2xl border border-rose-200 bg-rose-50 px-5 py-3.5 text-xs font-medium text-rose-800"
            >
              {validationError || loadError}
            </div>
          )}

          {/* Main 2-Column Workspace */}
          {loadingSelectors || loadingWorkflow ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-16 text-center shadow-2xs">
              <div className="flex items-center justify-center gap-2 text-xs text-slate-500">
                <div className="w-4 h-4 border-2 border-[#0D7A78] border-t-transparent rounded-full animate-spin" />
                <span>Loading approval workflow...</span>
              </div>
            </div>
          ) : !selectedItemId ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-12 text-center shadow-2xs">
              <h2 className="text-base font-semibold text-slate-900">
                No checklist item selected
              </h2>
              <p className="text-xs text-slate-500 mt-1 max-w-md mx-auto">
                Add items inside Checklist Builder first, then configure each document&apos;s sequential approval workflow here.
              </p>
              <Link
                href="/admin/checklists"
                className="mt-4 inline-flex items-center px-4 py-2 rounded-xl bg-[#0D7A78] hover:bg-[#096462] text-white text-xs font-semibold transition-colors"
              >
                Go to checklist templates
              </Link>
            </div>
          ) : (
            <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
              {/* Left Card: Sequential approval steps */}
              <section className="lg:col-span-8 bg-white rounded-2xl border border-slate-200/80 p-6 shadow-2xs space-y-5">
                <div>
                  <h2 className="text-lg font-bold text-slate-900">
                    Sequential approval steps
                  </h2>
                  <p className="text-xs text-slate-500 mt-1">
                    Each step starts after the previous step is approved.
                  </p>
                </div>

                {steps.length === 0 ? (
                  <div className="rounded-xl border border-dashed border-slate-200 bg-[#f8fafb] p-8 text-center">
                    <p className="text-xs font-semibold text-slate-700">
                      No approval steps configured yet
                    </p>
                    <p className="text-xs text-slate-500 mt-1">
                      Add one or more ordered review stages (for example, Legal review → Finance review → Final approval).
                    </p>
                  </div>
                ) : (
                  <div className="space-y-3">
                    {steps.map((step, index) => {
                      const isEditing = editingKey === step.localKey;
                      const stepNumberLabel = String(index + 1).padStart(2, "0");
                      const displayReviewer =
                        reviewerLookup.get(step.reviewerId)?.fullName ||
                        step.reviewerName ||
                        "Unassigned reviewer";

                      return (
                        <div
                          key={step.localKey}
                          className="rounded-xl border border-slate-200 bg-white p-4 shadow-2xs transition-colors hover:border-slate-300"
                        >
                          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                            <div className="flex items-start gap-3.5 min-w-0">
                              <span className="inline-flex items-center justify-center w-9 h-9 rounded-xl bg-[#eef7f6] text-[#0D7A78] text-xs font-bold shrink-0">
                                {stepNumberLabel}
                              </span>
                              <div className="min-w-0">
                                <div className="text-sm font-bold text-slate-900 truncate">
                                  {step.stepName || "Untitled step"}
                                </div>
                                <div className="text-xs text-slate-500 mt-0.5">
                                  Reviewer: <span className="font-medium text-slate-700">{displayReviewer}</span> · Due within{" "}
                                  <span className="font-medium text-slate-700">
                                    {step.dueInDays} {step.dueInDays === 1 ? "day" : "days"}
                                  </span>
                                </div>
                              </div>
                            </div>

                            <div className="flex flex-wrap items-center gap-1.5 shrink-0">
                              <button
                                type="button"
                                onClick={() =>
                                  setEditingKey(isEditing ? null : step.localKey)
                                }
                                className="px-2.5 py-1.5 rounded-lg border border-slate-200 bg-white hover:bg-slate-50 text-xs font-semibold text-[#0D7A78] transition-colors cursor-pointer"
                              >
                                {isEditing ? "Done" : "Edit step"}
                              </button>
                              <button
                                type="button"
                                disabled={index === 0}
                                onClick={() => handleMoveStep(index, "up")}
                                className="px-2.5 py-1.5 rounded-lg border border-slate-200 bg-white hover:bg-slate-50 disabled:opacity-40 text-xs font-medium text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed"
                              >
                                Move up
                              </button>
                              <button
                                type="button"
                                disabled={index === steps.length - 1}
                                onClick={() => handleMoveStep(index, "down")}
                                className="px-2.5 py-1.5 rounded-lg border border-slate-200 bg-white hover:bg-slate-50 disabled:opacity-40 text-xs font-medium text-slate-700 transition-colors cursor-pointer disabled:cursor-not-allowed"
                              >
                                Move down
                              </button>
                              <button
                                type="button"
                                onClick={() => handleRemoveStep(step.localKey)}
                                className="px-2.5 py-1.5 rounded-lg border border-rose-200 bg-white hover:bg-rose-50 text-xs font-medium text-rose-700 transition-colors cursor-pointer"
                              >
                                Remove
                              </button>
                            </div>
                          </div>

                          {isEditing && (
                            <div className="mt-4 pt-4 border-t border-slate-100 grid grid-cols-1 sm:grid-cols-12 gap-3">
                              <div className="sm:col-span-5">
                                <label
                                  htmlFor={`step-name-${step.localKey}`}
                                  className="block text-[11px] font-semibold text-slate-700 mb-1"
                                >
                                  Step name
                                </label>
                                <input
                                  id={`step-name-${step.localKey}`}
                                  type="text"
                                  maxLength={150}
                                  value={step.stepName}
                                  onChange={(e) =>
                                    handleStepFieldChange(step.localKey, "stepName", e.target.value)
                                  }
                                  placeholder="e.g. Legal review"
                                  className="w-full px-3 py-2 text-xs text-slate-900 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                                />
                              </div>

                              <div className="sm:col-span-4">
                                <label
                                  htmlFor={`step-reviewer-${step.localKey}`}
                                  className="block text-[11px] font-semibold text-slate-700 mb-1"
                                >
                                  Reviewer
                                </label>
                                <select
                                  id={`step-reviewer-${step.localKey}`}
                                  value={step.reviewerId}
                                  onChange={(e) =>
                                    handleStepFieldChange(step.localKey, "reviewerId", e.target.value)
                                  }
                                  className="w-full px-3 py-2 text-xs text-slate-900 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                                >
                                  <option value="">Select reviewer</option>
                                  {eligibleReviewers.map((rev) => (
                                    <option key={rev.id} value={rev.id}>
                                      {rev.fullName}
                                    </option>
                                  ))}
                                </select>
                              </div>

                              <div className="sm:col-span-3">
                                <label
                                  htmlFor={`step-due-${step.localKey}`}
                                  className="block text-[11px] font-semibold text-slate-700 mb-1"
                                >
                                  Due within (days)
                                </label>
                                <input
                                  id={`step-due-${step.localKey}`}
                                  type="number"
                                  min={1}
                                  max={365}
                                  value={step.dueInDays}
                                  onChange={(e) =>
                                    handleStepFieldChange(
                                      step.localKey,
                                      "dueInDays",
                                      Number(e.target.value)
                                    )
                                  }
                                  className="w-full px-3 py-2 text-xs text-slate-900 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                                />
                              </div>
                            </div>
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}

                <div className="pt-2">
                  <button
                    type="button"
                    onClick={handleAddStep}
                    disabled={eligibleReviewers.length === 0}
                    className="inline-flex items-center gap-1.5 px-4 py-2.5 rounded-xl border border-slate-300 bg-white hover:bg-slate-50 disabled:opacity-50 text-xs font-semibold text-slate-800 shadow-2xs transition-colors cursor-pointer disabled:cursor-not-allowed"
                  >
                    + Add approval step
                  </button>
                  {eligibleReviewers.length === 0 && (
                    <p className="text-[11px] text-amber-700 mt-2">
                      No active users with the Reviewer role were found. Create or activate a Reviewer account first.
                    </p>
                  )}
                </div>
              </section>

              {/* Right Card: Routing rules */}
              <aside className="lg:col-span-4 bg-white rounded-2xl border border-slate-200/80 p-6 shadow-2xs space-y-5">
                <div>
                  <h2 className="text-base font-bold text-slate-900">Routing rules</h2>
                  <p className="text-xs text-slate-500 mt-1">
                    Runtime behaviour for uploaded document versions.
                  </p>
                </div>

                <div className="space-y-3">
                  <div className="rounded-xl border border-slate-200/80 bg-[#f8fafb] p-3.5">
                    <div className="text-xs font-bold text-slate-800">On approval</div>
                    <p className="text-xs text-slate-600 mt-1 leading-relaxed">
                      Move to the next reviewer automatically.
                    </p>
                  </div>

                  <div className="rounded-xl border border-slate-200/80 bg-[#f8fafb] p-3.5">
                    <div className="text-xs font-bold text-slate-800">On rejection</div>
                    <p className="text-xs text-slate-600 mt-1 leading-relaxed">
                      Return to the client for correction with a required comment.
                    </p>
                  </div>

                  <div className="rounded-xl border border-slate-200/80 bg-[#f8fafb] p-3.5">
                    <div className="text-xs font-bold text-slate-800">On resubmission</div>
                    <p className="text-xs text-slate-600 mt-1 leading-relaxed">
                      Restart review for the new document version.
                    </p>
                  </div>
                </div>

                {steps.length > 0 && (
                  <div className="pt-4 border-t border-slate-100">
                    <div className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                      Configured sequence
                    </div>
                    <div className="mt-2 flex flex-wrap items-center gap-1.5 text-xs font-semibold text-[#0D7A78]">
                      {steps.map((s, idx) => (
                        <React.Fragment key={s.localKey}>
                          <span>{s.stepName.trim() || `Step ${idx + 1}`}</span>
                          {idx < steps.length - 1 && (
                            <span className="text-slate-400" aria-hidden="true">
                              →
                            </span>
                          )}
                        </React.Fragment>
                      ))}
                    </div>
                  </div>
                )}
              </aside>
            </div>
          )}
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}
