"use client";

import React, { Suspense, useEffect, useState, use } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";

export interface CaseDetailChecklistItem {
  id: string;
  documentName: string;
  requirementType: string;
  isRequired: boolean;
  assignedReviewer: string;
  assignedReviewerId?: string;
  dueDate?: string;
  dueDateDisplay: string;
  status: string;
}

export interface CaseDetailApprovalStep {
  id: string;
  step: string;
  reviewer: string;
  reviewerId?: string;
  dueDate?: string;
  dueDateDisplay: string;
  status: string;
}

export interface CaseDetailTimelineEvent {
  id: string;
  dateDisplay: string;
  title: string;
  description: string;
  status: string;
  timestampUtc?: string;
}

export interface CaseDetail {
  id: string;
  caseReference: string;
  clientCode: string;
  clientOrganisationName: string;
  clientTypeName: string;
  checklistTemplateName: string;
  caseOwnerName: string;
  startDate: string;
  stage: string;
  status: string;
  progressPercentage: number;
  requiredApprovedCount: number;
  requiredTotalCount: number;
  attentionBannerMessage?: string;
  attentionBannerSubtitle?: string;
  checklistItems: CaseDetailChecklistItem[];
  approvalSteps: CaseDetailApprovalStep[];
  timelineEvents: CaseDetailTimelineEvent[];
}

const FIGMA_SAMPLE_CASE: CaseDetail = {
  id: "case-0142",
  caseReference: "CASE-2026-0142",
  clientCode: "CL-1042",
  clientOrganisationName: "Aurelia Manufacturing Ltd",
  clientTypeName: "Enterprise",
  checklistTemplateName: "Enterprise onboarding v3",
  caseOwnerName: "Maya Chen",
  startDate: "2026-10-12T00:00:00Z",
  stage: "Document review",
  status: "In progress",
  progressPercentage: 33,
  requiredApprovedCount: 1,
  requiredTotalCount: 3,
  attentionBannerMessage: "Blocked and overdue work",
  attentionBannerSubtitle:
    "Tax certificate needs a client correction. Ownership declaration review is overdue (due 16 Oct 2026). Required documents must be approved for automatic completion; optional documents do not block completion.",
  checklistItems: [
    {
      id: "doc-1",
      documentName: "Company registration",
      requirementType: "Required",
      isRequired: true,
      assignedReviewer: "Rowan Ellis",
      dueDateDisplay: "14 Oct 2026",
      status: "Approved",
    },
    {
      id: "doc-2",
      documentName: "Ownership declaration",
      requirementType: "Required",
      isRequired: true,
      assignedReviewer: "Rowan Ellis",
      dueDateDisplay: "16 Oct 2026",
      status: "Pending review",
    },
    {
      id: "doc-3",
      documentName: "Tax certificate",
      requirementType: "Required",
      isRequired: true,
      assignedReviewer: "Rowan Ellis",
      dueDateDisplay: "20 Oct 2026",
      status: "Rejected",
    },
    {
      id: "doc-4",
      documentName: "Company profile",
      requirementType: "Optional",
      isRequired: false,
      assignedReviewer: "Rowan Ellis",
      dueDateDisplay: "22 Oct 2026",
      status: "Not submitted",
    },
  ],
  approvalSteps: [
    {
      id: "step-1",
      step: "Legal Review",
      reviewer: "Rowan Ellis",
      dueDateDisplay: "16 Oct 2026",
      status: "Pending review",
    },
    {
      id: "step-2",
      step: "Finance Review",
      reviewer: "Taylor Brooks",
      dueDateDisplay: "21 Oct 2026",
      status: "Awaiting prior step",
    },
    {
      id: "step-3",
      step: "Final Approval",
      reviewer: "Morgan Bell",
      dueDateDisplay: "23 Oct 2026",
      status: "Awaiting prior step",
    },
  ],
  timelineEvents: [
    {
      id: "tl-1",
      dateDisplay: "19 Oct · 09:10 · 2026",
      title: "Ownership declaration assigned",
      description: "Rowan Ellis · Legal Review",
      status: "Completed",
    },
    {
      id: "tl-2",
      dateDisplay: "18 Oct · 15:40 · 2026",
      title: "Tax certificate rejected",
      description: "Comment shared with Jordan Lee",
      status: "Completed",
    },
    {
      id: "tl-3",
      dateDisplay: "18 Oct · 11:20 · 2026",
      title: "Ownership declaration uploaded",
      description: "Version 2 retained with Version 1",
      status: "Completed",
    },
    {
      id: "tl-4",
      dateDisplay: "14 Oct · 14:05 · 2026",
      title: "Company registration approved",
      description: "Required document accepted",
      status: "Completed",
    },
    {
      id: "tl-5",
      dateDisplay: "12 Oct · 09:00 · 2026",
      title: "Case created",
      description: "Maya Chen · Enterprise onboarding v3",
      status: "Completed",
    },
  ],
};

function formatDisplayDate(dateStr?: string): string {
  if (!dateStr) return "12 Oct 2026";
  try {
    const d = new Date(dateStr);
    if (isNaN(d.getTime())) return dateStr;
    return d.toLocaleDateString("en-GB", {
      day: "2-digit",
      month: "short",
      year: "numeric",
    });
  } catch {
    return dateStr;
  }
}

function CaseDetailContent() {
  const router = useRouter();
  const params = useParams();
  const rawId = (params?.id as string) || "";

  const [caseData, setCaseData] = useState<CaseDetail>(FIGMA_SAMPLE_CASE);
  const [loading, setLoading] = useState<boolean>(true);
  const [selectedReplacementReviewer, setSelectedReplacementReviewer] = useState<string>("");
  const [reassignSuccess, setReassignSuccess] = useState<boolean>(false);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    let isCancelled = false;

    async function fetchCaseDetail() {
      try {
        setLoading(true);
        const token = localStorage.getItem("onboardflow_token");
        const headers: HeadersInit = token ? { Authorization: `Bearer ${token}` } : {};

        // Fetch live API data from GET /api/cases/{id}
        const res = await fetch(`${apiUrl}/api/cases/${encodeURIComponent(rawId)}`, { headers });
        if (!isCancelled && res.ok) {
          const data: CaseDetail = await res.json();
          setCaseData(data);
          return;
        }

        // Try onboarding cases fallback endpoint if /api/cases/{id} is not accessible
        const altRes = await fetch(`${apiUrl}/api/onboarding/cases/${encodeURIComponent(rawId)}`, { headers });
        if (!isCancelled && altRes.ok) {
          const altData = await altRes.json();
          // Map to CaseDetail shape if needed
          setCaseData((prev) => ({
            ...prev,
            id: altData.id || prev.id,
            caseReference: altData.referenceCode || prev.caseReference,
            clientOrganisationName: altData.clientOrganisation?.name || prev.clientOrganisationName,
            clientTypeName: altData.clientType?.name || prev.clientTypeName,
            caseOwnerName: altData.owner?.fullName || prev.caseOwnerName,
            status: altData.status || prev.status,
            progressPercentage: altData.progressPercentage ?? prev.progressPercentage,
            requiredApprovedCount: altData.approvedCount ?? prev.requiredApprovedCount,
            requiredTotalCount: altData.totalRequiredCount ?? prev.requiredTotalCount,
            checklistItems: (altData.items && altData.items.length > 0)
              ? altData.items.map((i: any) => ({
                  id: i.id,
                  documentName: i.documentName,
                  requirementType: i.isRequired ? "Required" : "Optional",
                  isRequired: i.isRequired,
                  assignedReviewer: i.reviewerName || "Rowan Ellis",
                  dueDateDisplay: i.dueDateDisplay || "14 Oct 2026",
                  status: i.status === "Needs correction" ? "Rejected" : (i.status === "In review" ? "Pending review" : i.status),
                }))
              : prev.checklistItems,
          }));
          return;
        }
      } catch (err) {
        console.warn("Using sample case details fallback:", err);
      } finally {
        if (!isCancelled) setLoading(false);
      }
    }

    if (rawId) {
      fetchCaseDetail();
    } else {
      setLoading(false);
    }

    return () => {
      isCancelled = true;
    };
  }, [rawId, apiUrl]);

  const handleReassign = (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedReplacementReviewer) return;
    setReassignSuccess(true);
    setTimeout(() => setReassignSuccess(false), 3000);
  };

  return (
    <WorkspaceLayout>
      <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
        <div className="max-w-6xl mx-auto space-y-6">
          {/* Top Breadcrumb & User Header Bar */}
          <div className="flex items-center justify-between text-xs text-slate-500 pb-2 border-b border-slate-200">
            <div className="flex items-center gap-1.5 font-medium">
              <Link href="/cases" className="text-slate-500 hover:text-slate-800 transition">
                Onboarding Cases
              </Link>
              <span>/</span>
              <span className="text-slate-700 font-semibold">{caseData.clientOrganisationName}</span>
            </div>
            <div className="text-slate-400 font-medium">
              Sample data · 19 Oct 2026 / <span className="text-slate-600 font-semibold">{caseData.caseOwnerName}</span>
            </div>
          </div>

          {/* Page Title & Status Header */}
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 pt-1">
            <div>
              <div className="text-[11px] font-bold tracking-wider text-blue-700 uppercase mb-1">
                ONBOARDING MANAGER WORKSPACE
              </div>
              <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                {caseData.clientOrganisationName}
              </h1>
              <p className="text-xs text-slate-500 mt-1 font-medium flex items-center gap-2">
                <span>{caseData.caseReference}</span>
                <span>·</span>
                <span>{caseData.clientCode || "CL-1042"}</span>
                <span>·</span>
                <span>{caseData.checklistTemplateName || "Enterprise onboarding v3"}</span>
              </p>
            </div>

            <div className="self-start sm:self-auto flex items-center gap-2">
              <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold bg-blue-50 text-blue-700 border border-blue-200/60 shadow-2xs">
                <span className="w-2 h-2 rounded-full border-2 border-blue-600 inline-block"></span>
                {caseData.status}
              </span>
            </div>
          </div>

          {/* Top Summary Row (2 Cards) */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
            {/* Case Information Card */}
            <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs">
              <h2 className="text-base font-bold text-slate-900 mb-5">Case information</h2>
              <div className="grid grid-cols-3 gap-4 text-xs">
                <div>
                  <span className="text-slate-400 block mb-1 text-[11px] font-medium">Case owner</span>
                  <span className="font-bold text-slate-900 text-sm">{caseData.caseOwnerName}</span>
                </div>
                <div>
                  <span className="text-slate-400 block mb-1 text-[11px] font-medium">Start date</span>
                  <span className="font-bold text-slate-900 text-sm">
                    {formatDisplayDate(caseData.startDate)}
                  </span>
                </div>
                <div>
                  <span className="text-slate-400 block mb-1 text-[11px] font-medium">Client type</span>
                  <span className="font-bold text-slate-900 text-sm">{caseData.clientTypeName}</span>
                </div>
              </div>
            </div>

            {/* Required Document Progress Card */}
            <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs flex flex-col justify-between">
              <div>
                <div className="flex items-center justify-between mb-2">
                  <h2 className="text-base font-bold text-slate-900">Required document progress</h2>
                  <span className="text-xs font-bold text-slate-800">
                    {caseData.requiredApprovedCount} of {caseData.requiredTotalCount}
                  </span>
                </div>
                <p className="text-[11px] text-slate-500 font-semibold mb-3">Required documents approved</p>
                <div className="w-full bg-slate-100 rounded-full h-2 overflow-hidden">
                  <div
                    className="bg-blue-600 h-2 rounded-full transition-all duration-500"
                    style={{ width: `${Math.min(100, Math.max(5, caseData.progressPercentage))}%` }}
                  ></div>
                </div>
              </div>
              <p className="text-[11px] text-slate-400 mt-4">
                Completion percentage: — Formula Pending confirmation
              </p>
            </div>
          </div>

          {/* Alert / Status Banner */}
          {(caseData.attentionBannerMessage || caseData.attentionBannerSubtitle) && (
            <div className="bg-[#fffbeb] border border-[#fef3c7] rounded-xl p-4 text-xs">
              <div className="font-bold text-[#b45309] mb-1">
                {caseData.attentionBannerMessage || "Blocked and overdue work"}
              </div>
              <div className="text-slate-700 leading-relaxed text-[11px]">
                {caseData.attentionBannerSubtitle ||
                  "Tax certificate needs a client correction. Ownership declaration review is overdue (due 16 Oct 2026). Required documents must be approved for automatic completion; optional documents do not block completion."}
              </div>
            </div>
          )}

          {/* Checklist & Requested Documents Table */}
          <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
            <div className="p-6 border-b border-slate-100">
              <h2 className="text-base font-bold text-slate-900">Checklist & requested documents</h2>
              <p className="text-xs text-slate-500 mt-0.5 font-medium">
                {caseData.checklistTemplateName || "Enterprise onboarding v3"} · {caseData.requiredTotalCount} required /{" "}
                {Math.max(0, caseData.checklistItems.length - caseData.requiredTotalCount)} optional
              </p>
            </div>

            <div className="overflow-x-auto">
              <table className="w-full text-left text-xs text-slate-700">
                <thead className="bg-slate-50/80 text-[11px] text-slate-400 font-semibold border-b border-slate-100">
                  <tr>
                    <th className="py-3 px-6">Requested document</th>
                    <th className="py-3 px-6">Requirement</th>
                    <th className="py-3 px-6">Assigned reviewer</th>
                    <th className="py-3 px-6">Due date</th>
                    <th className="py-3 px-6">Status</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100 font-medium">
                  {caseData.checklistItems.map((item) => (
                    <tr key={item.id} className="hover:bg-slate-50/60 transition">
                      <td className="py-4 px-6 font-semibold text-slate-900">{item.documentName}</td>
                      <td className="py-4 px-6 text-slate-500">{item.requirementType}</td>
                      <td className="py-4 px-6 text-slate-700">{item.assignedReviewer}</td>
                      <td className="py-4 px-6 text-slate-600">{item.dueDateDisplay}</td>
                      <td className="py-4 px-6">
                        {item.status === "Approved" ? (
                          <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200/60">
                            <svg className="w-3.5 h-3.5" viewBox="0 0 20 20" fill="currentColor">
                              <path
                                fillRule="evenodd"
                                d="M10 18a8 8 0 100-16 8 8 0 000 16zm3.857-9.809a.75.75 0 00-1.214-.882l-3.483 4.79-1.88-1.88a.75.75 0 10-1.06 1.061l2.5 2.5a.75.75 0 001.137-.089l4-5.5z"
                                clipRule="evenodd"
                              />
                            </svg>
                            Approved
                          </span>
                        ) : item.status === "Pending review" ? (
                          <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-amber-50 text-amber-700 border border-amber-200/60">
                            <svg className="w-3.5 h-3.5" viewBox="0 0 20 20" fill="currentColor">
                              <path
                                fillRule="evenodd"
                                d="M10 18a8 8 0 100-16 8 8 0 000 16zm.75-13a.75.75 0 00-1.5 0v5c0 .414.336.75.75.75h4a.75.75 0 000-1.5h-3.25V5z"
                                clipRule="evenodd"
                              />
                            </svg>
                            Pending review
                          </span>
                        ) : item.status === "Rejected" ? (
                          <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-rose-50 text-rose-700 border border-rose-200/60">
                            <svg className="w-3.5 h-3.5" viewBox="0 0 20 20" fill="currentColor">
                              <path
                                fillRule="evenodd"
                                d="M10 18a8 8 0 100-16 8 8 0 000 16zM8.28 7.22a.75.75 0 00-1.06 1.06L8.94 10l-1.72 1.72a.75.75 0 101.06 1.06L10 11.06l1.72 1.72a.75.75 0 101.06-1.06L11.06 10l1.72-1.72a.75.75 0 00-1.06-1.06L10 8.94 8.28 7.22z"
                                clipRule="evenodd"
                              />
                            </svg>
                            Rejected
                          </span>
                        ) : (
                          <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-slate-100 text-slate-600 border border-slate-200">
                            <span className="w-2 h-2 rounded-full border border-slate-400 inline-block"></span>
                            Not submitted
                          </span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          {/* Lower Two-Column Section */}
          <div className="grid grid-cols-1 lg:grid-cols-3 gap-6 items-start">
            {/* Left 2 Columns: Approval Sequence & Reassignment */}
            <div className="lg:col-span-2 space-y-6">
              {/* Ownership declaration / approval sequence */}
              <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
                <div className="p-6 border-b border-slate-100">
                  <h2 className="text-base font-bold text-slate-900">
                    Ownership declaration / approval sequence
                  </h2>
                  <p className="text-xs text-slate-400 mt-0.5 font-medium">
                    Sample sequence from PRD, not a fixed requirement
                  </p>
                </div>

                <div className="overflow-x-auto">
                  <table className="w-full text-left text-xs text-slate-700">
                    <thead className="bg-slate-50/80 text-[11px] text-slate-400 font-semibold border-b border-slate-100">
                      <tr>
                        <th className="py-3 px-6">Step</th>
                        <th className="py-3 px-6">Reviewer</th>
                        <th className="py-3 px-6">Due date</th>
                        <th className="py-3 px-6">Status</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-100 font-medium">
                      {caseData.approvalSteps.map((step) => (
                        <tr key={step.id} className="hover:bg-slate-50/60 transition">
                          <td className="py-4 px-6 font-semibold text-slate-900">{step.step}</td>
                          <td className="py-4 px-6 text-slate-700">{step.reviewer}</td>
                          <td className="py-4 px-6 text-slate-600">{step.dueDateDisplay}</td>
                          <td className="py-4 px-6">
                            {step.status === "Approved" ? (
                              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200/60">
                                Approved
                              </span>
                            ) : step.status === "Pending review" ? (
                              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-amber-50 text-amber-700 border border-amber-200/60">
                                Pending review
                              </span>
                            ) : (
                              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-amber-50 text-amber-600 border border-amber-200/60">
                                Awaiting prior step
                              </span>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                <div className="p-4 bg-slate-50/50 border-t border-slate-100 text-[11px] text-slate-400 font-medium">
                  Approval step due-date editing permissions: Pending confirmation
                </div>
              </div>

              {/* Reassign a pending review */}
              <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
                <div>
                  <h2 className="text-base font-bold text-slate-900">Reassign a pending review</h2>
                  <p className="text-xs text-slate-400 mt-0.5 font-medium">
                    Inline action specimen · Reviewer unavailable
                  </p>
                </div>

                <form onSubmit={handleReassign} className="space-y-4">
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 text-xs">
                    <div>
                      <label className="block text-slate-500 font-semibold mb-1.5">Pending task</label>
                      <input
                        type="text"
                        readOnly
                        value="Ownership declaration"
                        className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
                      />
                    </div>
                    <div>
                      <label className="block text-slate-500 font-semibold mb-1.5">Current reviewer</label>
                      <input
                        type="text"
                        readOnly
                        value="Rowan Ellis"
                        className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
                      />
                    </div>
                  </div>

                  <div>
                    <label className="block text-slate-500 font-semibold text-xs mb-1.5">
                      Replacement reviewer
                    </label>
                    <select
                      value={selectedReplacementReviewer}
                      onChange={(e) => setSelectedReplacementReviewer(e.target.value)}
                      className="w-full px-3.5 py-2.5 bg-white border border-slate-200 rounded-lg text-slate-700 text-xs font-medium focus:outline-none focus:ring-2 focus:ring-blue-500/20 focus:border-blue-500"
                    >
                      <option value="">Select reviewer ▾</option>
                      <option value="Taylor Brooks">Taylor Brooks (Finance)</option>
                      <option value="Morgan Bell">Morgan Bell (Compliance)</option>
                      <option value="Amara Silva">Amara Silva (Reviewer)</option>
                      <option value="Kasun Jayawardena">Kasun Jayawardena (Onboarding Manager)</option>
                    </select>
                  </div>

                  <p className="text-[11px] text-slate-400 leading-relaxed font-medium">
                    Availability scenario: current reviewer unavailable. Assignment eligibility restrictions: Pending confirmation
                  </p>

                  <div className="flex items-center gap-3 pt-1">
                    <button
                      type="submit"
                      disabled={!selectedReplacementReviewer}
                      className="px-4 py-2 bg-slate-100 hover:bg-slate-200 text-slate-700 disabled:opacity-50 text-xs font-semibold rounded-lg border border-slate-300 transition cursor-pointer disabled:cursor-not-allowed"
                    >
                      Reassign pending task
                    </button>
                    <button
                      type="button"
                      onClick={() => setSelectedReplacementReviewer("")}
                      className="px-4 py-2 text-slate-500 hover:text-slate-800 text-xs font-medium transition cursor-pointer"
                    >
                      Cancel
                    </button>
                  </div>

                  {reassignSuccess && (
                    <div className="p-3 bg-emerald-50 border border-emerald-200 text-emerald-700 text-xs rounded-lg font-medium">
                      Reviewer reassigned successfully to {selectedReplacementReviewer}.
                    </div>
                  )}

                  <p className="text-[11px] text-slate-400 leading-relaxed font-medium border-t border-slate-100 pt-3">
                    Manager and Administrator may reassign pending tasks when a reviewer is unavailable. No approval or rejection rights are granted here.
                  </p>
                </form>
              </div>
            </div>

            {/* Right Column: Timeline */}
            <div className="lg:col-span-1 bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
              <div>
                <h2 className="text-base font-bold text-slate-900">Timeline</h2>
                <p className="text-xs text-slate-400 mt-0.5 font-medium">
                  Case activity · 12–19 Oct 2026
                </p>
              </div>

              <div className="relative pl-6 space-y-6 before:absolute before:left-2 before:top-2 before:bottom-2 before:w-0.5 before:bg-slate-200">
                {caseData.timelineEvents.map((event, idx) => (
                  <div key={event.id || idx} className="relative">
                    {/* Circle icon */}
                    <div className="absolute -left-[23px] top-0.5 w-4 h-4 rounded-full border-2 border-blue-500 bg-white flex items-center justify-center">
                      <div className="w-1.5 h-1.5 rounded-full bg-blue-500"></div>
                    </div>

                    <div>
                      <div className="text-[11px] text-slate-400 font-semibold mb-0.5">
                        {event.dateDisplay}
                      </div>
                      <div className="text-xs font-bold text-slate-900">{event.title}</div>
                      <div className="text-[11px] text-slate-500 font-medium mt-0.5">
                        {event.description}
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>
      </div>
    </WorkspaceLayout>
  );
}

export default function CaseDetailPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f4f7f9] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
          Loading Case Details...
        </div>
      }
    >
      <CaseDetailContent />
    </Suspense>
  );
}
