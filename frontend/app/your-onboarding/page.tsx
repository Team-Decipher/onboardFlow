"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";

interface ClientCaseChecklistItem {
  id: string;
  documentName: string;
  requirementType: string;
  isRequired: boolean;
  assignedReviewer: string;
  dueDate?: string;
  dueDateDisplay: string;
  status: string;
  rejectionComment?: string | null;
  currentVersionNumber?: number | null;
}

interface ClientCaseTimelineEvent {
  id: string;
  dateDisplay: string;
  title: string;
  description: string;
  status: string;
}

interface ClientCaseDetail {
  id: string;
  clientOrganisationId: string;
  caseReference: string;
  clientCode: string;
  clientOrganisationName: string;
  clientTypeName: string;
  checklistTemplateName: string;
  caseOwnerName: string;
  caseOwnerEmail?: string | null;
  startDate: string;
  stage: string;
  status: string;
  progressPercentage: number;
  requiredApprovedCount: number;
  requiredTotalCount: number;
  attentionBannerMessage?: string | null;
  attentionBannerSubtitle?: string | null;
  checklistItems: ClientCaseChecklistItem[];
  timelineEvents: ClientCaseTimelineEvent[];
}

interface LoadErrorState {
  status?: number;
  title: string;
  message: string;
}

function formatDisplayDate(dateStr?: string): string {
  if (!dateStr) return "—";
  const d = new Date(dateStr);
  if (isNaN(d.getTime())) return dateStr;
  return d.toLocaleDateString("en-GB", {
    day: "2-digit",
    month: "short",
    year: "numeric",
  });
}

function YourOnboardingContent() {
  const searchParams = useSearchParams();
  const requestedCaseId = searchParams?.get("caseId") ?? null;

  const [caseData, setCaseData] = useState<ClientCaseDetail | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<LoadErrorState | null>(null);
  const [reloadNonce, setReloadNonce] = useState<number>(0);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    let isCancelled = false;

    async function loadMyCase() {
      try {
        const token =
          typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
        const headers: HeadersInit = token ? { Authorization: `Bearer ${token}` } : {};

        const endpoint = requestedCaseId
          ? `${apiUrl}/api/cases/${encodeURIComponent(requestedCaseId)}`
          : `${apiUrl}/api/cases/my`;

        const res = await fetch(endpoint, { headers });
        if (isCancelled) return;

        if (res.ok) {
          const data: ClientCaseDetail = await res.json();
          if (isCancelled) return;
          setCaseData(data);
          setError(null);
          return;
        }

        setCaseData(null);

        if (res.status === 401) {
          setError({
            status: 401,
            title: "Authentication required",
            message: "Your session has expired or you are not signed in. Please sign in to view your onboarding case.",
          });
          return;
        }

        if (res.status === 403) {
          setError({
            status: 403,
            title: "Access restricted",
            message: "You are not authorized to view onboarding cases outside your own client organisation.",
          });
          return;
        }

        if (res.status === 404) {
          setError({
            status: 404,
            title: "No onboarding case found",
            message: requestedCaseId
              ? `No onboarding case matching "${requestedCaseId}" was found.`
              : "No active onboarding case is currently linked to your client organisation.",
          });
          return;
        }

        setError({
          status: res.status,
          title: "Unable to load your onboarding case",
          message: `The server returned an unexpected response (${res.status}). Please try again.`,
        });
      } catch {
        if (!isCancelled) {
          setCaseData(null);
          setError({
            title: "Connection error",
            message: "Unable to reach the OnboardFlow API. Please check your connection and try again.",
          });
        }
      } finally {
        if (!isCancelled) {
          setLoading(false);
        }
      }
    }

    loadMyCase();

    return () => {
      isCancelled = true;
    };
  }, [apiUrl, requestedCaseId, reloadNonce]);

  if (loading) {
    return (
      <WorkspaceLayout breadcrumb="Your Onboarding">
        <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
          <div className="max-w-6xl mx-auto space-y-6">
            <div>
              <div className="text-[11px] font-bold tracking-wider text-blue-700 uppercase mb-1">
                CLIENT WORKSPACE
              </div>
              <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                Your Onboarding
              </h1>
            </div>
            <div className="bg-white rounded-2xl p-8 border border-slate-200/90 shadow-2xs flex items-center gap-3 text-xs text-slate-500 font-medium">
              <div className="w-4 h-4 border-2 border-blue-600 border-t-transparent rounded-full animate-spin" />
              <span>Loading your onboarding case...</span>
            </div>
          </div>
        </div>
      </WorkspaceLayout>
    );
  }

  if (error || !caseData) {
    const isForbidden = error?.status === 403;
    const isUnauthorized = error?.status === 401;
    const isNotFound = error?.status === 404;

    return (
      <WorkspaceLayout breadcrumb="My Onboarding">
        <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
          <div className="max-w-3xl mx-auto space-y-6">
            <div className="flex items-center gap-1.5 text-xs text-slate-500 pb-2 border-b border-slate-200 font-medium">
              <span>My Onboarding</span>
              <span>/</span>
              <span className="text-slate-700 font-semibold">{error?.title || "Unavailable"}</span>
            </div>

            <div className="bg-white rounded-2xl p-8 border border-slate-200/90 shadow-2xs space-y-4">
              <div
                className={`inline-flex items-center px-2.5 py-1 rounded-full text-[11px] font-semibold border ${
                  isForbidden || isUnauthorized
                    ? "bg-rose-50 text-rose-700 border-rose-200/60"
                    : "bg-slate-100 text-slate-600 border-slate-200"
                }`}
              >
                {error?.status ? `HTTP ${error.status}` : "Error"}
              </div>
              <h1 className="text-2xl font-extrabold text-slate-900 tracking-tight">
                {error?.title || "No onboarding case found"}
              </h1>
              <p className="text-sm text-slate-600">
                {error?.message || "Your onboarding case could not be loaded."}
              </p>

              <div className="flex items-center gap-3 pt-2">
                {isUnauthorized && (
                  <Link
                    href="/client/login"
                    className="px-4 py-2 bg-blue-600 hover:bg-blue-700 text-white text-xs font-semibold rounded-lg transition"
                  >
                    Sign in
                  </Link>
                )}
                {isForbidden && requestedCaseId && (
                  <Link
                    href="/your-onboarding"
                    onClick={() => {
                      setLoading(true);
                      setError(null);
                    }}
                    className="px-4 py-2 bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold rounded-lg transition"
                  >
                    Return to my onboarding case
                  </Link>
                )}
                {!isForbidden && !isUnauthorized && !isNotFound && (
                  <button
                    type="button"
                    onClick={() => {
                      setLoading(true);
                      setError(null);
                      setReloadNonce((n) => n + 1);
                    }}
                    className="px-4 py-2 bg-blue-600 hover:bg-blue-700 text-white text-xs font-semibold rounded-lg transition cursor-pointer"
                  >
                    Retry
                  </button>
                )}
              </div>
            </div>
          </div>
        </div>
      </WorkspaceLayout>
    );
  }

  const optionalCount = Math.max(
    0,
    caseData.checklistItems.length - caseData.requiredTotalCount
  );
  const actionRequiredItem = caseData.checklistItems.find(
    (item) =>
      item.isRequired &&
      (item.status === "Rejected" || item.status === "Needs correction")
  );
  const isComplete =
    caseData.status.toLowerCase() === "complete" ||
    caseData.status.toLowerCase() === "completed";

  return (
    <WorkspaceLayout breadcrumb="My Onboarding">
      <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
        <div className="max-w-6xl mx-auto space-y-6">
          {/* Top Breadcrumb */}
          <div className="flex items-center justify-between text-xs text-slate-500 pb-2 border-b border-slate-200">
            <div className="flex items-center gap-1.5 font-medium">
              <span className="text-slate-500">My Onboarding</span>
              <span>/</span>
              <span className="text-slate-700 font-semibold">My Onboarding</span>
            </div>
          </div>

          {/* Page Header */}
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 pt-1">
            <div>
              <div className="text-[11px] font-bold tracking-wider text-blue-700 uppercase mb-1">
                CLIENT WORKSPACE
              </div>
              <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                Your Onboarding
              </h1>
              <p className="text-xs text-slate-500 mt-1 font-medium">
                {caseData.clientOrganisationName} · Your case {caseData.caseReference}
              </p>
            </div>

            <div className="self-start sm:self-auto">
              {isComplete ? (
                <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200/70 shadow-2xs">
                  <span className="w-2 h-2 rounded-full bg-emerald-600 inline-block" />
                  Complete
                </span>
              ) : (
                <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold bg-blue-50 text-blue-700 border border-blue-200/70 shadow-2xs">
                  <span className="w-2 h-2 rounded-full border-2 border-blue-600 inline-block" />
                  {caseData.status}
                </span>
              )}
            </div>
          </div>

          {/* Top Summary Row */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
            {/* Your onboarding progress */}
            <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs flex flex-col justify-between space-y-4">
              <div>
                <h2 className="text-base font-bold text-slate-900">Your onboarding progress</h2>
                <p className="text-xs text-slate-400 font-medium mt-0.5">
                  {caseData.checklistTemplateName}
                </p>

                <div className="flex items-center justify-between mt-4 mb-2">
                  <span className="text-xs font-semibold text-slate-700">
                    Required documents approved
                  </span>
                  <span className="text-xs font-bold text-slate-900">
                    {caseData.requiredApprovedCount} of {caseData.requiredTotalCount}
                  </span>
                </div>

                <div className="w-full bg-slate-100 rounded-full h-2 overflow-hidden">
                  <div
                    className="bg-blue-600 h-2 rounded-full transition-all duration-500"
                    style={{
                      width: `${Math.min(100, Math.max(0, caseData.progressPercentage))}%`,
                    }}
                  />
                </div>
              </div>

              <p className="text-[11px] text-slate-500">
                Completion: {caseData.progressPercentage}% ({caseData.requiredApprovedCount} of{" "}
                {caseData.requiredTotalCount} required documents approved)
              </p>
            </div>

            {/* Your case team */}
            <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs flex flex-col justify-between space-y-3">
              <div>
                <h2 className="text-base font-bold text-slate-900 mb-3">Your case team</h2>
                <div className="text-sm font-bold text-slate-900">
                  {caseData.caseOwnerName} · Case owner
                </div>
              </div>
              <div className="text-xs text-slate-500 space-y-1">
                <div>
                  Started {formatDisplayDate(caseData.startDate)} · Client type:{" "}
                  {caseData.clientTypeName}
                </div>
                {caseData.caseOwnerEmail && <div>Contact: {caseData.caseOwnerEmail}</div>}
              </div>
            </div>
          </div>

          {/* Main Content + Timeline */}
          <div className="grid grid-cols-1 lg:grid-cols-3 gap-6 items-start">
            {/* Left 2 Columns */}
            <div className="lg:col-span-2 space-y-6">
              {/* Action Required Card */}
              {actionRequiredItem && (
                <div className="bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-3">
                  <div>
                    <h2 className="text-base font-bold text-slate-900">Action required</h2>
                    <p className="text-xs text-slate-400 font-medium mt-0.5">
                      {actionRequiredItem.documentName} · Required document
                    </p>
                  </div>

                  <div className="flex items-center justify-between gap-3 pt-1">
                    <div className="text-sm font-bold text-slate-900">
                      Please upload a corrected copy
                    </div>
                    <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-rose-50 text-rose-700 border border-rose-200/60">
                      {actionRequiredItem.status}
                    </span>
                  </div>

                  {actionRequiredItem.rejectionComment && (
                    <p className="text-xs text-slate-600 italic">
                      &ldquo;{actionRequiredItem.rejectionComment}&rdquo;
                    </p>
                  )}

                  <div className="pt-1">
                    <Link
                      href={
                        caseData.id &&
                        actionRequiredItem.id &&
                        typeof actionRequiredItem.currentVersionNumber === "number" &&
                        Number.isSafeInteger(actionRequiredItem.currentVersionNumber) &&
                        actionRequiredItem.currentVersionNumber >= 1
                          ? `/client/documents/upload?caseId=${encodeURIComponent(
                              caseData.id
                            )}&itemId=${encodeURIComponent(
                              actionRequiredItem.id
                            )}&itemName=${encodeURIComponent(
                              actionRequiredItem.documentName
                            )}&correction=true&version=${actionRequiredItem.currentVersionNumber}`
                          : caseData.id
                          ? `/client/documents?caseId=${encodeURIComponent(caseData.id)}`
                          : "/client/documents"
                      }
                      className="inline-flex items-center gap-2 px-4 py-2 bg-[#1d58d8] hover:bg-[#1a4dc0] text-white text-xs font-semibold rounded-lg shadow-2xs transition"
                    >
                      <span>Correct {actionRequiredItem.documentName.toLowerCase()}</span>
                    </Link>
                  </div>
                </div>
              )}

              {/* Requested Documents Table */}
              <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
                <div className="p-6 border-b border-slate-100">
                  <h2 className="text-base font-bold text-slate-900">Requested documents</h2>
                  <p className="text-xs text-slate-400 mt-0.5 font-medium">
                    {caseData.requiredTotalCount} required · {optionalCount} optional · Your own case only
                  </p>
                </div>

                {caseData.checklistItems.length === 0 ? (
                  <div className="p-8 text-center text-xs text-slate-500 font-medium">
                    No documents have been requested for this onboarding case yet.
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
                            <td className="py-4 px-6 font-semibold text-slate-900">
                              {item.documentName}
                            </td>
                            <td className="py-4 px-6 text-slate-500">{item.requirementType}</td>
                            <td className="py-4 px-6 text-slate-700">{item.assignedReviewer}</td>
                            <td className="py-4 px-6 text-slate-600">{item.dueDateDisplay}</td>
                            <td className="py-4 px-6">
                              {item.status === "Approved" ? (
                                <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200/60">
                                  Approved
                                </span>
                              ) : item.status === "Pending review" ? (
                                <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-amber-50 text-amber-700 border border-amber-200/60">
                                  Pending review
                                </span>
                              ) : item.status === "Rejected" || item.status === "Needs correction" ? (
                                <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-rose-50 text-rose-700 border border-rose-200/60">
                                  {item.status}
                                </span>
                              ) : (
                                <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-slate-100 text-slate-600 border border-slate-200">
                                  {item.status}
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

              {/* What happens next? */}
              <div className="bg-[#eff6ff] border border-blue-200/80 rounded-2xl p-5">
                <div className="text-xs font-bold text-blue-900">What happens next?</div>
                <p className="text-xs text-blue-800/80 mt-1 leading-relaxed font-normal">
                  {caseData.attentionBannerSubtitle
                    ? caseData.attentionBannerSubtitle
                    : "Your case completes automatically when all required documents are approved. Optional documents do not block completion."}
                </p>
              </div>
            </div>

            {/* Right Column: Timeline */}
            <div className="lg:col-span-1 bg-white rounded-2xl p-6 border border-slate-200/90 shadow-2xs space-y-4">
              <div>
                <h2 className="text-base font-bold text-slate-900">Timeline</h2>
                <p className="text-xs text-slate-400 mt-0.5 font-medium">Updates to your case</p>
              </div>

              {caseData.timelineEvents.length === 0 ? (
                <div className="py-6 text-center text-xs text-slate-500 font-medium">
                  No timeline updates recorded for your case yet.
                </div>
              ) : (
                <div className="relative pl-6 space-y-6 before:absolute before:left-2 before:top-2 before:bottom-2 before:w-0.5 before:bg-slate-200">
                  {caseData.timelineEvents.map((event) => (
                    <div key={event.id} className="relative">
                      <div className="absolute -left-[23px] top-0.5 w-4 h-4 rounded-full border-2 border-blue-500 bg-white flex items-center justify-center">
                        <div className="w-1.5 h-1.5 rounded-full bg-blue-500" />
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

export default function YourOnboardingPage() {
  return (
    <RoleGuard allowedRoles={["Client"]} loginPath="/client/login">
      <Suspense
        fallback={
          <WorkspaceLayout breadcrumb="Your Onboarding">
            <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
              <div className="max-w-6xl mx-auto space-y-6">
                <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                  Your Onboarding
                </h1>
              </div>
            </div>
          </WorkspaceLayout>
        }
      >
        <YourOnboardingContent />
      </Suspense>
    </RoleGuard>
  );
}
