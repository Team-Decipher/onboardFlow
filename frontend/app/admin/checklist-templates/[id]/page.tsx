"use client";

import React, { Suspense, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import Link from "next/link";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { useAuth } from "@/features/auth/hooks/useAuth";
import { ChecklistItemApprovalStep } from "@/features/approvals/types";

interface ChecklistItem {
  id: string;
  checklistTemplateId: string;
  documentName: string;
  isRequired: boolean;
  assignedReviewerId?: string | null;
  assignedReviewerName?: string | null;
  dueDays?: number | null;
  dueDate?: string | null;
  isOverdue?: boolean;
  orderIndex: number;
  approvalSteps?: ChecklistItemApprovalStep[];
  approvalStepSummary?: string[];
  isNew?: boolean;
}

interface ReviewerOption {
  id: string;
  fullName: string;
  role: string;
  email: string;
}

interface ClientTypeOption {
  id: string;
  name: string;
}

interface ChecklistTemplateDetail {
  id: string;
  name: string;
  version: string;
  description?: string;
  associatedClientTypeId?: string | null;
  associatedClientTypeName?: string | null;
  requiredCount: number;
  optionalCount: number;
  items: ChecklistItem[];
}

function getAuthHeaders(withJson = false): HeadersInit {
  const token =
    typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
  return {
    ...(withJson ? { "Content-Type": "application/json" } : {}),
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
  };
}

function formatItemList(rawItems: ChecklistItem[]): ChecklistItem[] {
  const todayStr = new Date().toISOString().split("T")[0];
  return rawItems.map((item) => {
    const formattedDueDate = item.dueDate ? item.dueDate.split("T")[0] : "";
    const isOverdue = Boolean(
      item.isOverdue || (formattedDueDate && formattedDueDate < todayStr)
    );
    return {
      ...item,
      dueDays: item.dueDays ?? null,
      dueDate: formattedDueDate,
      isOverdue,
      approvalSteps: item.approvalSteps ?? [],
      approvalStepSummary: item.approvalStepSummary ?? [],
    };
  });
}

function ChecklistBuilderContent() {
  const params = useParams();
  const router = useRouter();
  const { user } = useAuth();
  const canAssignReviewer =
    user?.role === "Administrator" || user?.role === "OnboardingManager";
  const canEditDue = user?.role === "Administrator";
  const templateId = (params?.id as string) || "";

  const [templateName, setTemplateName] = useState("");
  const [selectedClientTypeId, setSelectedClientTypeId] = useState<string>("");
  const [clientTypes, setClientTypes] = useState<ClientTypeOption[]>([]);
  const [reviewers, setReviewers] = useState<ReviewerOption[]>([]);
  const [items, setItems] = useState<ChecklistItem[]>([]);

  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [feedback, setFeedback] = useState<{
    type: "success" | "error";
    message: string;
  } | null>(null);

  const [editingModalItemId, setEditingModalItemId] = useState<string | null>(null);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    if (!templateId) return;
    let ignore = false;

    async function loadData() {
      try {
        const headers = getAuthHeaders();
        const [templateRes, reviewersRes, clientTypesRes] = await Promise.all([
          fetch(`${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}`, {
            headers,
          }),
          fetch(`${apiUrl}/api/checklist-templates/reviewers`, { headers }),
          fetch(`${apiUrl}/api/client-types`, { headers }),
        ]);

        if (ignore) return;

        if (templateRes.ok) {
          const tpl: ChecklistTemplateDetail = await templateRes.json();
          setTemplateName(tpl.name || "");
          if (tpl.associatedClientTypeId) {
            setSelectedClientTypeId(tpl.associatedClientTypeId);
          }
          setItems(formatItemList(tpl.items || []));
          setLoadError(null);
        } else if (templateRes.status === 404) {
          setLoadError("Checklist template was not found.");
        } else {
          setLoadError("Unable to load checklist template from the server.");
        }

        if (reviewersRes.ok) {
          const revData: ReviewerOption[] = await reviewersRes.json();
          setReviewers(revData || []);
        }

        if (clientTypesRes.ok) {
          const ctData: ClientTypeOption[] = await clientTypesRes.json();
          setClientTypes(ctData || []);
          setSelectedClientTypeId((prev) => prev || ctData[0]?.id || "");
        }
      } catch {
        if (!ignore) {
          setLoadError("Unable to reach the server while loading checklist template.");
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    }

    void loadData();
    return () => {
      ignore = true;
    };
  }, [templateId, apiUrl]);

  const activeModalItem =
    items.find((i) => i.id === editingModalItemId) ?? null;

  // US-14: Add Checklist Item
  const handleAddItem = async () => {
    const nextOrder = items.length + 1;
    const defaultReviewer = reviewers.find((r) => r.role === "Reviewer")?.id || reviewers[0]?.id || null;
    const defaultReviewerName =
      reviewers.find((r) => r.id === defaultReviewer)?.fullName || null;

    const tempId = `new-${Date.now()}`;
    const newItem: ChecklistItem = {
      id: tempId,
      checklistTemplateId: templateId,
      documentName: "New document requirement",
      isRequired: true,
      assignedReviewerId: defaultReviewer,
      assignedReviewerName: defaultReviewerName,
      dueDays: 2,
      dueDate: "",
      orderIndex: nextOrder,
      approvalSteps: [],
      approvalStepSummary: [],
      isNew: true,
    };

    setItems((prev) => [...prev, newItem]);

    try {
      const res = await fetch(
        `${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}/items`,
        {
          method: "POST",
          headers: getAuthHeaders(true),
          body: JSON.stringify({
            documentName: newItem.documentName,
            isRequired: newItem.isRequired,
            assignedReviewerId: newItem.assignedReviewerId,
            dueDays: newItem.dueDays,
            dueDate: null,
            orderIndex: nextOrder,
          }),
        }
      );

      if (res.ok) {
        const created: ChecklistItem = await res.json();
        const [formatted] = formatItemList([created]);
        setItems((prev) => prev.map((item) => (item.id === tempId ? formatted : item)));
        setFeedback({
          type: "success",
          message: `Added "${formatted.documentName}" to the checklist.`,
        });
      } else {
        setItems((prev) => prev.filter((item) => item.id !== tempId));
        setFeedback({ type: "error", message: "Unable to add checklist item." });
      }
    } catch {
      setItems((prev) => prev.filter((item) => item.id !== tempId));
      setFeedback({ type: "error", message: "Unable to reach the server to add item." });
    }
  };

  // US-15: Remove Checklist Item
  const handleRemoveItem = async (itemToRemove: ChecklistItem) => {
    const previousItems = items;
    const remaining = items
      .filter((i) => i.id !== itemToRemove.id)
      .map((item, idx) => ({ ...item, orderIndex: idx + 1 }));

    setItems(remaining);
    if (editingModalItemId === itemToRemove.id) {
      setEditingModalItemId(null);
    }

    if (itemToRemove.id.startsWith("new-")) {
      return;
    }

    try {
      const res = await fetch(
        `${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}/items/${encodeURIComponent(itemToRemove.id)}`,
        {
          method: "DELETE",
          headers: getAuthHeaders(),
        }
      );

      if (!res.ok) {
        throw new Error("Delete failed");
      }

      setFeedback({
        type: "success",
        message: `Removed "${itemToRemove.documentName}".`,
      });
    } catch {
      setItems(previousItems);
      setFeedback({
        type: "error",
        message: `Unable to remove "${itemToRemove.documentName}".`,
      });
    }
  };

  // Reorder Item Up/Down
  const handleMove = (index: number, direction: "up" | "down") => {
    const targetIndex = direction === "up" ? index - 1 : index + 1;
    if (targetIndex < 0 || targetIndex >= items.length) return;

    const updated = [...items];
    const temp = updated[index];
    updated[index] = updated[targetIndex];
    updated[targetIndex] = temp;

    const reordered = updated.map((item, idx) => ({
      ...item,
      orderIndex: idx + 1,
    }));

    setItems(reordered);
  };

  const handleFieldChange = (
    id: string,
    field: keyof ChecklistItem,
    value: ChecklistItem[keyof ChecklistItem]
  ) => {
    setItems((prev) =>
      prev.map((item) => {
        if (item.id !== id) return item;
        const updated = { ...item, [field]: value };
        if (field === "assignedReviewerId") {
          const rev = reviewers.find((r) => r.id === value);
          updated.assignedReviewerName = rev?.fullName || null;
        }
        return updated;
      })
    );
  };

  // US-18: Assign Reviewer
  const handleReviewerChange = async (itemId: string, newReviewerId: string | null) => {
    const item = items.find((i) => i.id === itemId);
    if (!item) return;

    const previousReviewerId = item.assignedReviewerId;
    const previousReviewerName = item.assignedReviewerName;
    const newRev = reviewers.find((r) => r.id === newReviewerId);
    const newRevName = newRev?.fullName || null;

    setItems((prev) =>
      prev.map((i) =>
        i.id === itemId
          ? { ...i, assignedReviewerId: newReviewerId, assignedReviewerName: newRevName }
          : i
      )
    );

    if (itemId.startsWith("new-")) return;

    try {
      const res = await fetch(
        `${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}/items/${encodeURIComponent(itemId)}/reviewer`,
        {
          method: "PUT",
          headers: getAuthHeaders(true),
          body: JSON.stringify({ reviewerId: newReviewerId }),
        }
      );

      if (!res.ok) {
        const errData = await res.json().catch(() => null);
        throw new Error(errData?.detail || errData?.message || "Failed to update reviewer.");
      }

      const updatedDto: ChecklistItem = await res.json();
      const [formatted] = formatItemList([updatedDto]);
      setItems((prev) => prev.map((i) => (i.id === itemId ? formatted : i)));

      setFeedback({
        type: "success",
        message: newRevName
          ? `Assigned "${newRevName}" to ${item.documentName}.`
          : `Cleared reviewer for ${item.documentName}.`,
      });
    } catch (err: unknown) {
      setItems((prev) =>
        prev.map((i) =>
          i.id === itemId
            ? { ...i, assignedReviewerId: previousReviewerId, assignedReviewerName: previousReviewerName }
            : i
        )
      );
      const errorMsg = err instanceof Error ? err.message : "Failed to assign reviewer.";
      setFeedback({ type: "error", message: errorMsg });
    }
  };

  // US-19: Set Due Limit
  const handleDueLimitChange = async (
    itemId: string,
    dueDays: number | null,
    dueDate: string | null
  ) => {
    const item = items.find((i) => i.id === itemId);
    if (!item) return;

    const previousDueDays = item.dueDays;
    const previousDueDate = item.dueDate;
    const previousIsOverdue = item.isOverdue;

    const todayStr = new Date().toISOString().split("T")[0];
    const computedOverdue = Boolean(dueDate && dueDate < todayStr);

    setItems((prev) =>
      prev.map((i) =>
        i.id === itemId
          ? { ...i, dueDays, dueDate, isOverdue: computedOverdue }
          : i
      )
    );

    if (itemId.startsWith("new-")) return;

    try {
      const res = await fetch(
        `${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}/items/${encodeURIComponent(itemId)}/due`,
        {
          method: "PUT",
          headers: getAuthHeaders(true),
          body: JSON.stringify({
            dueDays: dueDays || null,
            dueDate: dueDate ? new Date(dueDate).toISOString() : null,
          }),
        }
      );

      if (!res.ok) {
        const errData = await res.json().catch(() => null);
        throw new Error(errData?.detail || errData?.message || "Failed to update deadline.");
      }

      setFeedback({
        type: "success",
        message: `Updated due limit for "${item.documentName}".`,
      });
    } catch (err: unknown) {
      setItems((prev) =>
        prev.map((i) =>
          i.id === itemId
            ? { ...i, dueDays: previousDueDays, dueDate: previousDueDate, isOverdue: previousIsOverdue }
            : i
        )
      );
      const errorMsg = err instanceof Error ? err.message : "Failed to update deadline.";
      setFeedback({ type: "error", message: errorMsg });
    }
  };

  // Bulk Save Checklist
  const handleSaveChecklist = async () => {
    setSaving(true);
    setFeedback(null);

    const payload = {
      checklistName: templateName.trim(),
      associatedClientTypeId: selectedClientTypeId || null,
      items: items.map((item, idx) => ({
        id: item.id.startsWith("new-") ? null : item.id,
        documentName: item.documentName.trim(),
        isRequired: item.isRequired,
        assignedReviewerId: item.assignedReviewerId || null,
        dueDays: item.dueDays || null,
        dueDate: item.dueDate ? new Date(item.dueDate).toISOString() : null,
        orderIndex: idx + 1,
      })),
    };

    try {
      const res = await fetch(
        `${apiUrl}/api/checklist-templates/${encodeURIComponent(templateId)}/items/bulk`,
        {
          method: "PUT",
          headers: getAuthHeaders(true),
          body: JSON.stringify(payload),
        }
      );

      if (!res.ok) {
        const errData = await res.json().catch(() => null);
        throw new Error(
          errData?.detail || errData?.message || "Failed to save checklist to database."
        );
      }

      const savedItems: ChecklistItem[] = await res.json();
      setItems(formatItemList(savedItems));
      setFeedback({ type: "success", message: "Checklist saved successfully!" });
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : "Failed to save checklist.";
      setFeedback({ type: "error", message: msg });
    } finally {
      setSaving(false);
    }
  };

  const firstPersistedItem = items.find((i) => !i.id.startsWith("new-"));
  const defaultSequenceHref = firstPersistedItem
    ? `/checklists/${encodeURIComponent(templateId)}/items/${encodeURIComponent(firstPersistedItem.id)}/workflow`
    : "/approval-workflows";

  return (
    <RoleGuard allowedRoles={["Administrator"]}>
      <WorkspaceLayout breadcrumb="Checklist builder">
        <div className="max-w-6xl mx-auto space-y-6">
          {/* Sub-navigation link back to templates */}
          <div className="flex items-center justify-between text-xs text-slate-500">
            <Link
              href="/admin/checklists"
              className="inline-flex items-center gap-1.5 font-semibold text-[#0D7A78] hover:text-[#096462] transition-colors"
            >
              <span aria-hidden="true">←</span>
              <span>Back to checklist templates</span>
            </Link>
          </div>

          {/* Page Header */}
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
            <div>
              <h1 className="text-2xl sm:text-3xl font-bold text-slate-900 tracking-tight">
                Checklist Builder
              </h1>
              <p className="text-sm text-slate-500 mt-1">
                {templateName ? `${templateName} · ` : ""}Ordered document requirements &amp; approval sequences
              </p>
            </div>

            <div className="flex items-center gap-2.5">
              <button
                type="button"
                onClick={() => router.push("/admin/checklists")}
                className="px-4 py-2 bg-white hover:bg-slate-50 text-slate-700 text-xs font-semibold rounded-xl border border-slate-300 shadow-2xs transition cursor-pointer"
              >
                Cancel
              </button>
              <button
                type="button"
                disabled={saving || loading || Boolean(loadError)}
                onClick={handleSaveChecklist}
                className="px-5 py-2 bg-[#0D7A78] hover:bg-[#096462] text-white text-xs font-semibold rounded-xl shadow-sm transition disabled:opacity-50 flex items-center gap-1.5 cursor-pointer disabled:cursor-not-allowed"
              >
                {saving && (
                  <span className="w-3.5 h-3.5 border-2 border-white border-t-transparent rounded-full animate-spin" />
                )}
                <span>{saving ? "Saving..." : "Save checklist"}</span>
              </button>
            </div>
          </div>

          {/* Error / Feedback */}
          {loadError && (
            <div
              role="alert"
              className="p-4 rounded-2xl border border-rose-200 bg-rose-50 text-xs font-medium text-rose-800"
            >
              {loadError}
            </div>
          )}

          {feedback && (
            <div
              role="status"
              className={`p-3.5 rounded-xl text-xs font-medium flex items-center justify-between border ${
                feedback.type === "success"
                  ? "bg-emerald-50 border-emerald-200 text-emerald-800"
                  : "bg-rose-50 border-rose-200 text-rose-800"
              }`}
            >
              <span>{feedback.message}</span>
              <button
                type="button"
                onClick={() => setFeedback(null)}
                className="text-slate-500 hover:text-slate-800 font-semibold"
              >
                Dismiss
              </button>
            </div>
          )}

          {loading ? (
            <div className="bg-white rounded-2xl border border-slate-200/80 p-16 text-center shadow-2xs">
              <div className="flex items-center justify-center gap-2 text-xs text-slate-500">
                <div className="w-4 h-4 border-2 border-[#0D7A78] border-t-transparent rounded-full animate-spin" />
                <span>Loading checklist builder...</span>
              </div>
            </div>
          ) : (
            <>
              {/* Template Info Row */}
              <div className="grid grid-cols-1 md:grid-cols-2 gap-5">
                <div>
                  <label
                    htmlFor="checklistName"
                    className="block text-xs font-bold text-slate-700 mb-1.5"
                  >
                    Checklist name
                  </label>
                  <input
                    id="checklistName"
                    type="text"
                    value={templateName}
                    onChange={(e) => setTemplateName(e.target.value)}
                    className="w-full px-3.5 py-2.5 text-xs text-slate-800 bg-white border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78] shadow-2xs"
                    placeholder="e.g. Enterprise onboarding"
                  />
                </div>

                <div>
                  <label
                    htmlFor="associatedClientType"
                    className="block text-xs font-bold text-slate-700 mb-1.5"
                  >
                    Associated client type
                  </label>
                  <select
                    id="associatedClientType"
                    value={selectedClientTypeId}
                    onChange={(e) => setSelectedClientTypeId(e.target.value)}
                    className="w-full px-3.5 py-2.5 text-xs text-slate-800 bg-white border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78] shadow-2xs cursor-pointer"
                  >
                    {clientTypes.map((ct) => (
                      <option key={ct.id} value={ct.id}>
                        {ct.name}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              {/* Ordered Checklist Items Card */}
              <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
                <div className="flex items-center justify-between border-b border-slate-100 pb-4">
                  <div>
                    <h2 className="text-base font-bold text-slate-900">
                      Ordered checklist items
                    </h2>
                    <p className="text-xs text-slate-500 mt-0.5">
                      Configure document requirements, deadlines, and multi-stage approval workflows.
                    </p>
                  </div>

                  <button
                    type="button"
                    onClick={handleAddItem}
                    className="inline-flex items-center gap-1.5 px-3.5 py-2 bg-white hover:bg-slate-50 text-slate-700 text-xs font-semibold rounded-xl border border-slate-300 shadow-2xs transition cursor-pointer"
                  >
                    + Add item
                  </button>
                </div>

                {items.length === 0 ? (
                  <div className="py-12 text-center text-slate-500 text-xs">
                    No items in this checklist yet. Click <strong>+ Add item</strong> above to add requirements.
                  </div>
                ) : (
                  <div className="space-y-3">
                    {items.map((item, index) => {
                      const summarySteps =
                        item.approvalStepSummary && item.approvalStepSummary.length > 0
                          ? item.approvalStepSummary
                          : item.approvalSteps && item.approvalSteps.length > 0
                          ? item.approvalSteps.map((s) => s.stepName)
                          : [];
                      const isMultiStep = summarySteps.length > 1;
                      const workflowHref = `/checklists/${encodeURIComponent(templateId)}/items/${encodeURIComponent(item.id)}/workflow`;

                      return (
                        <div
                          key={item.id}
                          className="bg-white rounded-xl p-4 border border-slate-200/90 shadow-2xs flex flex-col xl:flex-row xl:items-center gap-4 hover:border-slate-300 transition"
                        >
                          {/* Row Number & Reorder Arrows */}
                          <div className="flex items-center gap-2.5 shrink-0">
                            <span className="font-bold text-sm text-slate-800 w-5 text-center">
                              {item.orderIndex}
                            </span>
                            <div className="flex flex-col gap-0.5">
                              <button
                                type="button"
                                disabled={index === 0}
                                onClick={() => handleMove(index, "up")}
                                className="text-[10px] text-slate-400 hover:text-slate-700 disabled:opacity-25 leading-none cursor-pointer"
                                title="Move up"
                              >
                                ▲
                              </button>
                              <button
                                type="button"
                                disabled={index === items.length - 1}
                                onClick={() => handleMove(index, "down")}
                                className="text-[10px] text-slate-400 hover:text-slate-700 disabled:opacity-25 leading-none cursor-pointer"
                                title="Move down"
                              >
                                ▼
                              </button>
                            </div>
                          </div>

                          {/* Fields */}
                          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-3 flex-1 min-w-0">
                            <div>
                              <label className="block text-[11px] font-bold text-slate-700 mb-1">
                                Document name
                              </label>
                              <input
                                type="text"
                                value={item.documentName}
                                onChange={(e) =>
                                  handleFieldChange(item.id, "documentName", e.target.value)
                                }
                                placeholder="Document title"
                                className="w-full px-3 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                              />
                            </div>

                            <div>
                              <label className="block text-[11px] font-bold text-slate-700 mb-1">
                                Requirement
                              </label>
                              <select
                                value={item.isRequired ? "Required" : "Optional"}
                                onChange={(e) =>
                                  handleFieldChange(
                                    item.id,
                                    "isRequired",
                                    e.target.value === "Required"
                                  )
                                }
                                className="w-full px-3 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78] cursor-pointer"
                              >
                                <option value="Required">Required</option>
                                <option value="Optional">Optional</option>
                              </select>
                            </div>

                            {/* REVIEWER column (14/Checklist builder.png) */}
                            <div>
                              <label className="block text-[11px] font-bold text-slate-700 mb-1">
                                Reviewer / Approval workflow
                              </label>
                              {isMultiStep ? (
                                <div className="space-y-1">
                                  <Link
                                    href={workflowHref}
                                    className="inline-flex flex-wrap items-center gap-1 px-2.5 py-1.5 rounded-lg bg-[#eef7f6] border border-[#c2e5dc] text-xs font-semibold text-[#0D7A78] hover:bg-[#dff1ee] transition-colors"
                                  >
                                    <span>{summarySteps.join(" → ")}</span>
                                  </Link>
                                  <div className="text-[11px] text-slate-500">
                                    {summarySteps.length}-step sequence ·{" "}
                                    <Link
                                      href={workflowHref}
                                      className="font-semibold text-[#0D7A78] hover:underline"
                                    >
                                      Edit workflow
                                    </Link>
                                  </div>
                                </div>
                              ) : (
                                <div className="space-y-1">
                                  <select
                                    value={item.assignedReviewerId || ""}
                                    disabled={!canAssignReviewer}
                                    onChange={(e) =>
                                      handleReviewerChange(item.id, e.target.value || null)
                                    }
                                    className="w-full px-3 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78] cursor-pointer disabled:bg-slate-100 disabled:cursor-not-allowed"
                                  >
                                    <option value="">Unassigned (None)</option>
                                    {reviewers
                                      .filter((r) => r.role === "Reviewer")
                                      .map((rev) => (
                                        <option key={rev.id} value={rev.id}>
                                          {rev.fullName}
                                        </option>
                                      ))}
                                  </select>
                                  {!item.id.startsWith("new-") && (
                                    <Link
                                      href={workflowHref}
                                      className="inline-flex items-center gap-1 text-[11px] font-semibold text-[#0D7A78] hover:underline"
                                    >
                                      <span>Approval workflow →</span>
                                    </Link>
                                  )}
                                </div>
                              )}
                            </div>

                            <div>
                              <label className="block text-[11px] font-bold text-slate-700 mb-1">
                                Due days
                              </label>
                              <input
                                type="number"
                                min={1}
                                max={365}
                                value={item.dueDays ?? ""}
                                disabled={!canEditDue}
                                onChange={(e) =>
                                  handleDueLimitChange(
                                    item.id,
                                    e.target.value ? Number(e.target.value) : null,
                                    item.dueDate || null
                                  )
                                }
                                placeholder="1–365"
                                className="w-full px-3 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78] disabled:bg-slate-100"
                              />
                            </div>

                            <div>
                              <label className="block text-[11px] font-bold text-slate-700 mb-1">
                                Due date
                                {item.isOverdue && (
                                  <span className="ml-2 inline-flex items-center px-1.5 py-0.5 text-[10px] font-semibold bg-red-100 text-red-700 rounded-full leading-none">
                                    Overdue
                                  </span>
                                )}
                              </label>
                              <input
                                type="date"
                                value={item.dueDate || ""}
                                disabled={!canEditDue}
                                onChange={(e) =>
                                  handleDueLimitChange(
                                    item.id,
                                    item.dueDays ?? null,
                                    e.target.value || null
                                  )
                                }
                                className="w-full px-3 py-2 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-[#0D7A78] disabled:bg-slate-100"
                              />
                            </div>
                          </div>

                          {/* Actions: Edit item & Remove */}
                          <div className="flex items-center gap-2 shrink-0">
                            {!item.id.startsWith("new-") && (
                              <button
                                type="button"
                                onClick={() => setEditingModalItemId(item.id)}
                                className="px-2.5 py-1.5 rounded-lg border border-slate-200 bg-white hover:bg-slate-50 text-xs font-semibold text-slate-700 transition cursor-pointer"
                              >
                                Edit item
                              </button>
                            )}
                            <button
                              type="button"
                              onClick={() => handleRemoveItem(item)}
                              className="inline-flex items-center gap-1 text-rose-600 hover:text-rose-800 text-xs font-medium px-2.5 py-1.5 rounded-lg hover:bg-rose-50 transition cursor-pointer"
                            >
                              Remove
                            </button>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>

              {/* Sequential Approval Configuration Section */}
              <div className="grid grid-cols-1 lg:grid-cols-3 gap-5">
                <div className="lg:col-span-2 bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs flex flex-col justify-between">
                  <div>
                    <h3 className="text-base font-bold text-slate-900">
                      Sequential approval configuration
                    </h3>
                    <p className="text-xs text-slate-500 mt-1">
                      Example: Legal review → Finance review → Final approval
                    </p>
                    <p className="text-xs text-slate-400 mt-3">
                      Configure ordered approval chains, reviewers, and due-in-days SLAs per checklist document.
                    </p>
                  </div>

                  <div className="mt-5">
                    <Link
                      href={defaultSequenceHref}
                      className="inline-flex items-center gap-2 px-4 py-2 bg-white hover:bg-slate-50 text-[#0D7A78] text-xs font-semibold rounded-xl border border-[#c2e5dc] shadow-2xs transition"
                    >
                      <span>Configure approval sequence →</span>
                    </Link>
                  </div>
                </div>

                <div className="bg-[#e6f4f1] border border-[#c2e5dc] rounded-2xl p-5 flex flex-col justify-center">
                  <div className="text-xs font-bold text-[#0c6258]">
                    Configuration rules
                  </div>
                  <p className="text-xs text-[#1e5852] mt-1 leading-relaxed">
                    Approval sequences configured here apply automatically to newly uploaded and resubmitted documents without mutating already-decided case steps.
                  </p>
                </div>
              </div>
            </>
          )}
        </div>

        {/* Checklist Item Modal (40/Checklist item.png) */}
        {activeModalItem && (
          <div
            role="dialog"
            aria-modal="true"
            aria-labelledby="checklist-item-modal-title"
            className="fixed inset-0 z-50 bg-slate-950/60 backdrop-blur-xs flex items-center justify-center p-4"
          >
            <div className="bg-white w-full max-w-lg rounded-2xl shadow-2xl border border-slate-200 overflow-hidden">
              <div className="px-6 py-4 bg-[#0d272d] text-white flex items-center justify-between">
                <div>
                  <h2 id="checklist-item-modal-title" className="text-base font-bold">
                    Checklist item
                  </h2>
                  <p className="text-xs text-[#9bb7be] mt-0.5">
                    {templateName}
                  </p>
                </div>
                <button
                  type="button"
                  onClick={() => setEditingModalItemId(null)}
                  className="text-xs text-[#9bb7be] hover:text-white font-semibold cursor-pointer"
                >
                  Close
                </button>
              </div>

              <div className="p-6 space-y-4">
                <div>
                  <label className="block text-xs font-semibold text-slate-700 mb-1">
                    Document name
                  </label>
                  <input
                    type="text"
                    value={activeModalItem.documentName}
                    onChange={(e) =>
                      handleFieldChange(activeModalItem.id, "documentName", e.target.value)
                    }
                    className="w-full px-3.5 py-2 text-xs text-slate-900 border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                  />
                </div>

                <div className="grid grid-cols-2 gap-3">
                  <div>
                    <label className="block text-xs font-semibold text-slate-700 mb-1">
                      Requirement
                    </label>
                    <select
                      value={activeModalItem.isRequired ? "Required" : "Optional"}
                      onChange={(e) =>
                        handleFieldChange(
                          activeModalItem.id,
                          "isRequired",
                          e.target.value === "Required"
                        )
                      }
                      className="w-full px-3.5 py-2 text-xs text-slate-900 border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                    >
                      <option value="Required">Required</option>
                      <option value="Optional">Optional</option>
                    </select>
                  </div>

                  <div>
                    <label className="block text-xs font-semibold text-slate-700 mb-1">
                      Review due-in days
                    </label>
                    <input
                      type="number"
                      min={1}
                      max={365}
                      value={activeModalItem.dueDays ?? ""}
                      disabled={!canEditDue}
                      onChange={(e) =>
                        handleDueLimitChange(
                          activeModalItem.id,
                          e.target.value ? Number(e.target.value) : null,
                          activeModalItem.dueDate || null
                        )
                      }
                      className="w-full px-3.5 py-2 text-xs text-slate-900 border border-slate-300 rounded-xl focus:outline-none focus:ring-2 focus:ring-[#0D7A78]"
                    />
                  </div>
                </div>

                {/* Approval workflow summary section */}
                <div className="rounded-xl border border-slate-200 bg-[#f8fafb] p-4 space-y-2.5">
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-xs font-bold text-slate-800">
                      Approval workflow
                    </span>
                    <Link
                      href={`/checklists/${encodeURIComponent(templateId)}/items/${encodeURIComponent(activeModalItem.id)}/workflow`}
                      className="text-xs font-semibold text-[#0D7A78] hover:underline"
                    >
                      Configure approval workflow →
                    </Link>
                  </div>

                  {activeModalItem.approvalSteps && activeModalItem.approvalSteps.length > 0 ? (
                    <ol className="space-y-1.5">
                      {activeModalItem.approvalSteps.map((st, idx) => (
                        <li
                          key={`${st.sequenceOrder}-${st.reviewerId}`}
                          className="text-xs text-slate-600 flex items-center justify-between"
                        >
                          <span>
                            <span className="font-semibold text-slate-800">
                              {String(idx + 1).padStart(2, "0")} {st.stepName}
                            </span>{" "}
                            · {st.reviewerName || "Reviewer"}
                          </span>
                          <span className="text-[11px] text-slate-500">
                            {st.dueInDays}d
                          </span>
                        </li>
                      ))}
                    </ol>
                  ) : (
                    <p className="text-xs text-slate-500">
                      {activeModalItem.assignedReviewerName
                        ? `Single reviewer: ${activeModalItem.assignedReviewerName}`
                        : "No reviewer or approval sequence configured yet."}
                    </p>
                  )}
                </div>

                <div className="flex items-center justify-end gap-2.5 pt-2">
                  <button
                    type="button"
                    onClick={() => setEditingModalItemId(null)}
                    className="px-4 py-2 rounded-xl border border-slate-200 bg-white hover:bg-slate-50 text-xs font-semibold text-slate-700 cursor-pointer"
                  >
                    Close
                  </button>
                  <button
                    type="button"
                    onClick={async () => {
                      setEditingModalItemId(null);
                      await handleSaveChecklist();
                    }}
                    className="px-4 py-2 rounded-xl bg-[#0D7A78] hover:bg-[#096462] text-white text-xs font-semibold cursor-pointer"
                  >
                    Save item
                  </button>
                </div>
              </div>
            </div>
          </div>
        )}
      </WorkspaceLayout>
    </RoleGuard>
  );
}

export default function ChecklistBuilderPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f4f7f9] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
          Loading Checklist Builder...
        </div>
      }
    >
      <ChecklistBuilderContent />
    </Suspense>
  );
}
