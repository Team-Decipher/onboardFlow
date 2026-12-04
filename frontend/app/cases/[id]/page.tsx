"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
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

interface LoadErrorState {
  status?: number;
  title: string;
  message: string;
}

function formatDisplayDate(dateStr?: string): string {
  if (!dateStr) return "—";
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
  const params = useParams();
  const rawId = (params?.id as string) || "";

  const [caseData, setCaseData] = useState<CaseDetail | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<LoadErrorState | null>(null);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    let isCancelled = false;

    async function fetchCaseDetail() {
      if (!rawId) {
        if (!isCancelled) {
          setError({
            status: 404,
            title: "Case not found",
            message: "No case identifier was provided.",
          });
          setLoading(false);
        }
        return;
      }

      try {
        const token = localStorage.getItem("onboardflow_token");
        const headers: HeadersInit = token ? { Authorization: `Bearer ${token}` } : {};

        const res = await fetch(`${apiUrl}/api/cases/${encodeURIComponent(rawId)}`, { headers });

        if (isCancelled) return;

        if (res.ok) {
          const data: CaseDetail = await res.json();
          setCaseData(data);
          setError(null);
          return;
        }

        if (res.status === 401) {
          setError({
            status: 401,
            title: "Authentication required",
            message: "Your session has expired or you are not signed in. Please sign in to view case details.",
          });
          return;
        }

        if (res.status === 403) {
          setError({
            status: 403,
            title: "Access denied",
            message: "You do not have permission to view this onboarding case.",
          });
          return;
        }

        if (res.status === 404) {
          setError({
            status: 404,
            title: "Case not found",
            message: `No onboarding case matching "${rawId}" was found.`,
          });
          return;
        }

        setError({
          status: res.status,
          title: "Unable to load case details",
          message: `The server returned an unexpected response (${res.status}). Please try again later.`,
        });
      } catch {
        if (!isCancelled) {
          setError({
            title: "Connection error",
            message: "Unable to reach the OnboardFlow API. Please verify the backend service is running and try again.",
          });
        }
      } finally {
        if (!isCancelled) {
          setLoading(false);
        }
      }
    }

    fetchCaseDetail();

    return () => {
      isCancelled = true;
    };
  }, [rawId, apiUrl]);

  if (loading) {
    return (
      <WorkspaceLayout breadcrumb="Onboarding Cases / Loading...">
        <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
          <div className="max-w-6xl mx-auto space-y-6">
            <div className="bg-white rounded-2xl p-8 border border-slate-200/90 shadow-2xs flex items-center gap-3 text-xs text-slate-500 font-medium">
              <div className="w-4 h-4 border-2 border-blue-600 border-t-transparent rounded-full animate-spin" />
              <span>Loading onboarding case details...</span>
            </div>
          </div>
        </div>
      </WorkspaceLayout>
    );
  }

  if (error || !caseData) {
    return (
      <WorkspaceLayout breadcrumb="Onboarding Cases / Error">
        <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
          <div className="max-w-3xl mx-auto space-y-6">
            <div className="flex items-center gap-1.5 text-xs text-slate-500 pb-2 border-b border-slate-200 font-medium">
              <Link href="/cases" className="text-slate-500 hover:text-slate-800 transition">
                Onboarding Cases
              </Link>
              <span>/</span>
              <span className="text-slate-700 font-semibold">{error?.title || "Case not found"}</span>
            </div>

            <div className="bg-white rounded-2xl p-8 border border-slate-200/90 shadow-2xs space-y-4">
              <div className="inline-flex items-center px-2.5 py-1 rounded-full text-[11px] font-semibold bg-rose-50 text-rose-700 border border-rose-200/60">
                {error?.status ? `HTTP ${error.status}` : "Error"}
              </div>
              <h1 className="text-2xl font-extrabold text-slate-900 tracking-tight">
                {error?.title || "Case not found"}
              </h1>
              <p className="text-sm text-slate-600">
                {error?.message || "The requested onboarding case could not be loaded."}
              </p>
              <div className="flex items-center gap-3 pt-2">
                <Link
                  href="/cases"
                  className="px-4 py-2 bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold rounded-lg transition"
                >
                  ← Back to Onboarding Cases
                </Link>
                {error?.status === 401 && (
                  <Link
                    href="/login"
                    className="px-4 py-2 bg-blue-600 hover:bg-blue-700 text-white text-xs font-semibold rounded-lg transition"
                  >
                    Sign in
                  </Link>
                )}
              </div>
            </div>
          </div>
        </div>
      </WorkspaceLayout>
    );
  }

  const pendingChecklistItem = caseData.checklistItems.find((i) => i.status === "Pending review");

  return (
    <WorkspaceLayout breadcrumb={`Onboarding Cases / ${caseData.clientOrganisationName}`}>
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
            <div className="text-slate-500 font-medium">
              Owner: <span className="text-slate-700 font-semibold">{caseData.caseOwnerName}</span>
            </div>
          </div>

          {/* Page Title & Status Header */}
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 pt-1">
            <div>
              <div className="text-[11px] font-bold tracking-wider text-blue-700 uppercase mb-1">
                ONBOARDING CASE WORKSPACE
              </div>
              <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                {caseData.clientOrganisationName}
              </h1>
              <p className="text-xs text-slate-500 mt-1 font-medium flex items-center gap-2">
                <span>{caseData.caseReference}</span>
                <span>·</span>
                <span>{caseData.clientCode}</span>
                <span>·</span>
                <span>{caseData.checklistTemplateName}</span>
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
                    style={{ width: `${Math.min(100, Math.max(0, caseData.progressPercentage))}%` }}
                  ></div>
                </div>
              </div>
              <p className="text-[11px] text-slate-500 mt-4">
                Completion: {caseData.progressPercentage}% ({caseData.requiredApprovedCount} of {caseData.requiredTotalCount} required documents approved)
              </p>
            </div>
          </div>

          {/* Alert / Status Banner */}
          {caseData.attentionBannerMessage && (
            <div className="bg-[#fffbeb] border border-[#fef3c7] rounded-xl p-4 text-xs">
              <div className="font-bold text-[#b45309] mb-1">
                {caseData.attentionBannerMessage}
              </div>
              {caseData.attentionBannerSubtitle && (
                <div className="text-slate-700 leading-relaxed text-[11px]">
                  {caseData.attentionBannerSubtitle}
                </div>
              )}
            </div>
          )}

          {/* Checklist & Requested Documents Table */}
          <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
            <div className="p-6 border-b border-slate-100">
              <h2 className="text-base font-bold text-slate-900">Checklist & requested documents</h2>
              <p className="text-xs text-slate-500 mt-0.5 font-medium">
                {caseData.checklistTemplateName} · {caseData.requiredTotalCount} required /{" "}
                {Math.max(0, caseData.checklistItems.length - caseData.requiredTotalCount)} optional
              </p>
            </div>

            {caseData.checklistItems.length === 0 ? (
              <div className="p-8 text-center text-xs text-slate-500 font-medium">
                No checklist items have been configured for this case yet.
              </div>
            ) : (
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
                          ) : item.status.trim().toLowerCase() === "needs correction" ||
                            item.status.trim().toLowerCase() === "needscorrection" ? (
                            <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-amber-50 text-amber-700 border border-amber-200/60">
                              <svg className="w-3.5 h-3.5" viewBox="0 0 20 20" fill="currentColor">
                                <path
                                  fillRule="evenodd"
                                  d="M10 18a8 8 0 100-16 8 8 0 000 16zm0-12a.75.75 0 01.75.75v4a.75.75 0 01-1.5 0v-4A.75.75 0 0110 6zm0 8a1 1 0 100-2 1 1 0 000 2z"
                                  clipRule="evenodd"
                                />
                              </svg>
                              Needs correction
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
            )}
          </div>

          {/* Lower Two-Column Section */}
          <div className="grid grid-cols-1 lg:grid-cols-3 gap-6 items-start">
            {/* Left 2 Columns: Approval Sequence & Reassignment */}
            <div className="lg:col-span-2 space-y-6">
              {/* Approval sequence */}
              <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
                <div className="p-6 border-b border-slate-100">
                  <h2 className="text-base font-bold text-slate-900">
                    Approval sequence
                  </h2>
                  <p className="text-xs text-slate-400 mt-0.5 font-medium">
                    Document review and approval routing stages
                  </p>
                </div>

                {caseData.approvalSteps.length === 0 ? (
                  <div className="p-8 text-center text-xs text-slate-500 font-medium">
                    No approval steps have been routed for this case yet.
                  </div>
                ) : (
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
                )}
              </div>

              {/* Reassign a pending review (Not yet implemented) */}
              <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
                <div className="flex items-center justify-between">
                  <div>
                    <h2 className="text-base font-bold text-slate-900">Reassign a pending review</h2>
                    <p className="text-xs text-slate-400 mt-0.5 font-medium">
                      Reviewer reassignment is not yet available in this release.
                    </p>
                  </div>
                  <span className="px-2.5 py-1 rounded-full text-[11px] font-semibold bg-slate-100 text-slate-500 border border-slate-200">
                    Not yet implemented
                  </span>
                </div>

                <div className="space-y-4 opacity-60">
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 text-xs">
                    <div>
                      <label className="block text-slate-500 font-semibold mb-1.5">Pending task</label>
                      <input
                        type="text"
                        readOnly
                        disabled
                        value={pendingChecklistItem?.documentName || "None"}
                        className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
                      />
                    </div>
                    <div>
                      <label className="block text-slate-500 font-semibold mb-1.5">Current reviewer</label>
                      <input
                        type="text"
                        readOnly
                        disabled
                        value={pendingChecklistItem?.assignedReviewer || "Unassigned"}
                        className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-700 text-xs font-medium cursor-not-allowed"
                      />
                    </div>
                  </div>

                  <div>
                    <label className="block text-slate-500 font-semibold text-xs mb-1.5">
                      Replacement reviewer
                    </label>
                    <select
                      disabled
                      value=""
                      className="w-full px-3.5 py-2.5 bg-slate-50 border border-slate-200 rounded-lg text-slate-500 text-xs font-medium cursor-not-allowed"
                    >
                      <option value="">Reviewer reassignment unavailable</option>
                    </select>
                  </div>

                  <div className="flex items-center gap-3 pt-1">
                    <button
                      type="button"
                      disabled
                      className="px-4 py-2 bg-slate-100 text-slate-400 text-xs font-semibold rounded-lg border border-slate-200 cursor-not-allowed"
                    >
                      Reassign pending task
                    </button>
                  </div>
                </div>
              </div>
            </div>

            {/* Right Column: Timeline */}
            <div className="lg:col-span-1 bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
              <div>
                <h2 className="text-base font-bold text-slate-900">Timeline</h2>
                <p className="text-xs text-slate-400 mt-0.5 font-medium">
                  Case activity
                </p>
              </div>

              {caseData.timelineEvents.length === 0 ? (
                <div className="py-6 text-center text-xs text-slate-500 font-medium">
                  No timeline activity recorded for this case yet.
                </div>
              ) : (
                <div className="relative pl-6 space-y-6 before:absolute before:left-2 before:top-2 before:bottom-2 before:w-0.5 before:bg-slate-200">
                  {caseData.timelineEvents.map((event, idx) => (
                    <div key={event.id || idx} className="relative">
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
              )}
            </div>
          </div>
        </div>
      </div>
    </WorkspaceLayout>
  );
}

export default function CaseDetailPage() {
  return (
    <RoleGuard allowedRoles={["Administrator", "OnboardingManager", "Reviewer"]}>
      <Suspense
        fallback={
          <div className="min-h-screen bg-[#f4f7f9] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
            Loading Case Details...
          </div>
        }
      >
        <CaseDetailContent />
      </Suspense>
    </RoleGuard>
  );
}
