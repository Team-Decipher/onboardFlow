"use client";

import React, { Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";

export interface CaseSummary {
  id: string;
  caseReference: string;
  clientOrganisationName: string;
  caseOwnerName: string;
  startDate: string;
  stage: string;
  status: string;
  ownerUserId?: string;
  clientOrganisationId?: string;
  clientTypeId?: string;
  clientTypeName?: string;
}

interface FilterOptions {
  stages: string[];
  owners: { id: string; fullName: string }[];
  clientTypes: { id: string; name: string }[];
  statuses: string[];
}

function formatDate(dateStr: string) {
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

function CasesContent() {
  const router = useRouter();

  const [cases, setCases] = useState<CaseSummary[]>([]);
  const [filterOptions, setFilterOptions] = useState<FilterOptions>({
    stages: [],
    owners: [],
    clientTypes: [],
    statuses: [],
  });

  const [search, setSearch] = useState("");
  const [stageFilter, setStageFilter] = useState("All stages");
  const [ownerFilter, setOwnerFilter] = useState("All owners");
  const [clientTypeFilter, setClientTypeFilter] = useState("All client types");
  const [statusFilter, setStatusFilter] = useState("All statuses");
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reloadNonce, setReloadNonce] = useState(0);
  const [filtersLoading, setFiltersLoading] = useState(false);
  const [filtersError, setFiltersError] = useState<string | null>(null);
  const [filtersReloadNonce, setFiltersReloadNonce] = useState(0);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    let isCancelled = false;

    async function loadFilters() {
      try {
        const token = typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
        const headers: HeadersInit = {
          "Content-Type": "application/json",
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
        };

        const filtersRes = await fetch(`${apiUrl}/api/cases/filters`, { headers });
        if (isCancelled) return;

        if (filtersRes.ok) {
          const filterData = (await filtersRes.json()) as Partial<FilterOptions> | null;
          if (isCancelled) return;
          if (!filterData || typeof filterData !== "object") {
            setFiltersError("Received invalid filter options from the server.");
            return;
          }
          setFilterOptions({
            stages: Array.isArray(filterData.stages) ? filterData.stages : [],
            owners: Array.isArray(filterData.owners) ? filterData.owners : [],
            clientTypes: Array.isArray(filterData.clientTypes) ? filterData.clientTypes : [],
            statuses: Array.isArray(filterData.statuses) ? filterData.statuses : [],
          });
          setFiltersError(null);
        } else if (filtersRes.status === 401) {
          setFiltersError("Your session has expired or you are not signed in. Unable to load filter options.");
        } else if (filtersRes.status === 403) {
          setFiltersError("You do not have permission to load filter options.");
        } else if (filtersRes.status === 404) {
          setFiltersError("Filter options were not found (404). Please try again.");
        } else {
          setFiltersError(`Unable to load filter options (${filtersRes.status}). Please try again.`);
        }
      } catch {
        if (!isCancelled) {
          setFiltersError("Unable to load filter options. Please check your connection and try again.");
        }
      } finally {
        if (!isCancelled) {
          setFiltersLoading(false);
        }
      }
    }

    loadFilters();
    return () => {
      isCancelled = true;
    };
  }, [apiUrl, filtersReloadNonce]);

  useEffect(() => {
    let isCancelled = false;

    async function loadCases() {
      try {
        const token = typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
        const headers: HeadersInit = {
          "Content-Type": "application/json",
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
        };

        const params = new URLSearchParams();
        if (search.trim()) params.append("search", search.trim());
        if (stageFilter !== "All stages") params.append("stage", stageFilter);
        if (ownerFilter !== "All owners") params.append("ownerId", ownerFilter);
        if (clientTypeFilter !== "All client types") params.append("clientType", clientTypeFilter);
        if (statusFilter !== "All statuses") params.append("status", statusFilter);

        const casesRes = await fetch(`${apiUrl}/api/cases?${params.toString()}`, { headers });
        if (isCancelled) return;

        if (casesRes.ok) {
          const data: CaseSummary[] = await casesRes.json();
          setCases(Array.isArray(data) ? data : []);
          setError(null);
        } else if (casesRes.status === 401) {
          setCases([]);
          setError("Your session has expired or you are not signed in. Please sign in to view cases.");
        } else if (casesRes.status === 403) {
          setCases([]);
          setError("You do not have permission to view onboarding cases.");
        } else {
          setCases([]);
          setError(`Unable to load onboarding cases (${casesRes.status}). Please try again.`);
        }
      } catch {
        if (!isCancelled) {
          setCases([]);
          setError("Unable to reach the OnboardFlow API. Please verify the backend service is running.");
        }
      } finally {
        if (!isCancelled) setLoading(false);
      }
    }

    const timer = setTimeout(loadCases, 200);
    return () => {
      isCancelled = true;
      clearTimeout(timer);
    };
  }, [apiUrl, search, stageFilter, ownerFilter, clientTypeFilter, statusFilter, reloadNonce]);

  const hasActiveFilters = Boolean(
    search.trim() ||
      stageFilter !== "All stages" ||
      ownerFilter !== "All owners" ||
      clientTypeFilter !== "All client types" ||
      statusFilter !== "All statuses"
  );

  const handleClearFilters = () => {
    setLoading(true);
    setSearch("");
    setStageFilter("All stages");
    setOwnerFilter("All owners");
    setClientTypeFilter("All client types");
    setStatusFilter("All statuses");
  };

  const firstCaseId = cases[0]?.id;
  const firstCaseRef = cases[0]?.caseReference;

  return (
    <WorkspaceLayout breadcrumb="Onboarding Cases">
      <div className="flex-1 bg-[#f4f7f9] min-w-0 p-8 text-slate-800">
        <div className="max-w-6xl mx-auto space-y-6">
          {/* Top Breadcrumb */}
          <div className="flex items-center justify-between text-xs text-slate-500 pb-2 border-b border-slate-200">
            <div className="flex items-center gap-1.5 font-medium">
              <span className="text-slate-500">Onboarding Cases</span>
              <span>/</span>
              <span className="text-slate-700 font-semibold">Case register</span>
            </div>
          </div>

          {/* Page Header */}
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 pt-1">
            <div>
              <div className="text-[11px] font-bold tracking-wider text-blue-700 uppercase mb-1">
                ONBOARDING WORKSPACE
              </div>
              <h1 className="text-3xl font-extrabold text-slate-900 tracking-tight">
                Onboarding Cases
              </h1>
              <p className="text-xs text-slate-500 mt-1 font-medium">
                Search cases, filter by status, client type, or owner, and keep onboarding moving.
              </p>
            </div>

            <div>
              <button
                type="button"
                onClick={() => router.push("/manager/cases/create")}
                className="px-5 py-2.5 bg-[#1d58d8] hover:bg-[#1a4dc0] active:bg-[#163fa1] text-white text-xs font-semibold rounded-lg shadow-sm transition flex items-center gap-1.5 cursor-pointer"
              >
                <span className="text-sm font-bold leading-none">+</span>
                <span>Create case</span>
              </button>
            </div>
          </div>

          {/* Search & Filters Row */}
          <div className="flex flex-col xl:flex-row items-stretch xl:items-center gap-3 pt-1">
            {/* Search Input (US-10) */}
            <div className="relative flex-1 min-w-[200px]">
              <div className="pointer-events-none absolute inset-y-0 left-0 pl-3.5 flex items-center text-slate-400">
                <svg className="w-4 h-4" fill="none" stroke="currentColor" strokeWidth={2} viewBox="0 0 24 24">
                  <path strokeLinecap="round" strokeLinejoin="round" d="M21 21l-6-6m2-5a7 7 0 11-14 0 7 7 0 0114 0z" />
                </svg>
              </div>
              <input
                type="text"
                value={search}
                onChange={(e) => {
                  setLoading(true);
                  setSearch(e.target.value);
                }}
                placeholder="Search Case ID or client"
                className="w-full pl-10 pr-8 py-2.5 text-xs text-slate-800 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-blue-600 focus:border-transparent transition shadow-2xs placeholder-slate-400"
              />
              {search && (
                <button
                  type="button"
                  onClick={() => {
                    setLoading(true);
                    setSearch("");
                  }}
                  aria-label="Clear search"
                  className="absolute inset-y-0 right-0 pr-3 flex items-center text-slate-400 hover:text-slate-600 cursor-pointer"
                >
                  ✕
                </button>
              )}
            </div>

            {/* Filter: All client types */}
            <div className="relative w-full sm:w-44">
              <select
                aria-label="Filter by client type"
                value={clientTypeFilter}
                onChange={(e) => {
                  setLoading(true);
                  setClientTypeFilter(e.target.value);
                }}
                className="w-full px-3.5 py-2.5 text-xs text-slate-700 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-blue-600 focus:border-transparent appearance-none pr-8 cursor-pointer shadow-2xs font-medium"
              >
                <option value="All client types">All client types</option>
                {filterOptions.clientTypes.map((ct) => (
                  <option key={ct.id} value={ct.id}>
                    {ct.name}
                  </option>
                ))}
              </select>
              <div className="pointer-events-none absolute inset-y-0 right-0 flex items-center px-2.5 text-slate-400">
                <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 9l-7 7-7-7" />
                </svg>
              </div>
            </div>

            {/* Filter: All stages */}
            <div className="relative w-full sm:w-44">
              <select
                aria-label="Filter by stage"
                value={stageFilter}
                onChange={(e) => {
                  setLoading(true);
                  setStageFilter(e.target.value);
                }}
                className="w-full px-3.5 py-2.5 text-xs text-slate-700 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-blue-600 focus:border-transparent appearance-none pr-8 cursor-pointer shadow-2xs font-medium"
              >
                <option value="All stages">All stages</option>
                {filterOptions.stages.map((st) => (
                  <option key={st} value={st}>
                    {st}
                  </option>
                ))}
              </select>
              <div className="pointer-events-none absolute inset-y-0 right-0 flex items-center px-2.5 text-slate-400">
                <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 9l-7 7-7-7" />
                </svg>
              </div>
            </div>

            {/* Filter: All owners */}
            <div className="relative w-full sm:w-44">
              <select
                aria-label="Filter by owner"
                value={ownerFilter}
                onChange={(e) => {
                  setLoading(true);
                  setOwnerFilter(e.target.value);
                }}
                className="w-full px-3.5 py-2.5 text-xs text-slate-700 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-blue-600 focus:border-transparent appearance-none pr-8 cursor-pointer shadow-2xs font-medium"
              >
                <option value="All owners">All owners</option>
                {filterOptions.owners.map((ow) => (
                  <option key={ow.id} value={ow.id}>
                    {ow.fullName}
                  </option>
                ))}
              </select>
              <div className="pointer-events-none absolute inset-y-0 right-0 flex items-center px-2.5 text-slate-400">
                <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 9l-7 7-7-7" />
                </svg>
              </div>
            </div>

            {/* Filter: All statuses */}
            <div className="relative w-full sm:w-40">
              <select
                aria-label="Filter by status"
                value={statusFilter}
                onChange={(e) => {
                  setLoading(true);
                  setStatusFilter(e.target.value);
                }}
                className="w-full px-3.5 py-2.5 text-xs text-slate-700 bg-white border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-blue-600 focus:border-transparent appearance-none pr-8 cursor-pointer shadow-2xs font-medium"
              >
                <option value="All statuses">All statuses</option>
                {filterOptions.statuses.map((st) => (
                  <option key={st} value={st}>
                    {st}
                  </option>
                ))}
              </select>
              <div className="pointer-events-none absolute inset-y-0 right-0 flex items-center px-2.5 text-slate-400">
                <svg className="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                  <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M19 9l-7 7-7-7" />
                </svg>
              </div>
            </div>

            {/* Clear filters button */}
            <button
              type="button"
              disabled={!hasActiveFilters}
              onClick={handleClearFilters}
              className="px-3.5 py-2.5 bg-white hover:bg-slate-50 text-slate-700 disabled:text-slate-500 disabled:opacity-60 disabled:cursor-not-allowed text-xs font-semibold rounded-lg border border-slate-300 shadow-2xs transition whitespace-nowrap cursor-pointer"
            >
              Clear filters
            </button>
          </div>

          {/* Filter Options Error State */}
          {filtersError && (
            <div className="bg-amber-50 border border-amber-200 rounded-xl p-3.5 flex flex-col sm:flex-row sm:items-center justify-between gap-3 text-xs text-amber-900">
              <span className="font-medium">{filtersError}</span>
              <button
                type="button"
                aria-label="Retry loading filter options"
                disabled={filtersLoading}
                onClick={() => {
                  setFiltersLoading(true);
                  setFiltersError(null);
                  setFiltersReloadNonce((n) => n + 1);
                }}
                className="px-3 py-1.5 bg-white hover:bg-amber-100 text-amber-800 disabled:opacity-60 font-semibold rounded-lg border border-amber-200 transition self-start sm:self-auto cursor-pointer disabled:cursor-not-allowed"
              >
                {filtersLoading ? "Retrying..." : "Retry"}
              </button>
            </div>
          )}

          {/* API Error State */}
          {error && (
            <div className="bg-rose-50 border border-rose-200 rounded-xl p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3 text-xs text-rose-800">
              <span className="font-medium">{error}</span>
              <button
                type="button"
                onClick={() => {
                  setLoading(true);
                  setError(null);
                  setReloadNonce((n) => n + 1);
                }}
                className="px-3 py-1.5 bg-white hover:bg-rose-100 text-rose-700 font-semibold rounded-lg border border-rose-200 transition self-start sm:self-auto cursor-pointer"
              >
                Retry
              </button>
            </div>
          )}

          {/* Case Register Card */}
          <div className="bg-white rounded-2xl border border-slate-200/90 shadow-2xs overflow-hidden">
            {/* Card Header */}
            <div className="p-6 border-b border-slate-100">
              <h2 className="text-base font-bold text-slate-900">Case register</h2>
              <p className="text-xs text-slate-400 mt-0.5">
                {cases.length} {cases.length === 1 ? "case" : "cases"} · Select a case to view its checklist, documents and timeline
              </p>
            </div>

            {/* Table */}
            <div className="overflow-x-auto">
              <table className="w-full text-left border-collapse">
                <thead>
                  <tr className="border-b border-slate-100 text-[11px] font-bold text-slate-500 uppercase tracking-wider bg-slate-50/50">
                    <th className="py-3 px-6">Case / client</th>
                    <th className="py-3 px-6">Client type</th>
                    <th className="py-3 px-6">Case owner</th>
                    <th className="py-3 px-6">Start date</th>
                    <th className="py-3 px-6">Stage</th>
                    <th className="py-3 px-6">Status</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100 text-xs">
                  {loading ? (
                    <tr>
                      <td colSpan={6} className="py-12 text-center text-slate-400 font-medium">
                        Loading cases...
                      </td>
                    </tr>
                  ) : cases.length === 0 ? (
                    <tr>
                      <td colSpan={6} className="py-16 text-center text-slate-400">
                        <div className="w-12 h-12 rounded-full bg-slate-50 flex items-center justify-center mx-auto mb-3 text-slate-300">
                          <svg className="w-6 h-6" fill="none" stroke="currentColor" strokeWidth={1.5} viewBox="0 0 24 24">
                            <path strokeLinecap="round" strokeLinejoin="round" d="M21 21l-6-6m2-5a7 7 0 11-14 0 7 7 0 0114 0z" />
                          </svg>
                        </div>
                        <div className="font-semibold text-slate-700 text-sm">
                          {error ? "Could not load cases" : "No matching cases found"}
                        </div>
                        <p className="text-xs text-slate-400 mt-1 max-w-sm mx-auto">
                          {error
                            ? "Resolve the connection or authentication issue above and retry."
                            : "Try adjusting your search query or clear the active filters."}
                        </p>
                        {!error && hasActiveFilters && (
                          <button
                            type="button"
                            onClick={handleClearFilters}
                            className="mt-4 inline-flex items-center px-4 py-2 rounded-lg bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold transition cursor-pointer"
                          >
                            Clear filters
                          </button>
                        )}
                      </td>
                    </tr>
                  ) : (
                    cases.map((c) => {
                      const isComplete =
                        c.status.toLowerCase() === "complete" ||
                        c.status.toLowerCase() === "completed";

                      return (
                        <tr
                          key={c.id}
                          onClick={() => router.push(`/cases/${c.id}`)}
                          className="hover:bg-slate-50/80 transition cursor-pointer group"
                        >
                          {/* Case / Client */}
                          <td className="py-4 px-6">
                            <Link
                              href={`/cases/${c.id}`}
                              className="font-bold text-slate-900 group-hover:text-blue-700 transition"
                            >
                              {c.caseReference}
                            </Link>
                            <div className="text-slate-500 text-[11px] mt-0.5">
                              {c.clientOrganisationName}
                            </div>
                          </td>

                          {/* Client Type */}
                          <td className="py-4 px-6 text-slate-600 font-medium">
                            {c.clientTypeName || "Standard"}
                          </td>

                          {/* Case Owner */}
                          <td className="py-4 px-6 text-slate-700 font-medium">
                            {c.caseOwnerName}
                          </td>

                          {/* Start Date */}
                          <td className="py-4 px-6 text-slate-600">
                            {formatDate(c.startDate)}
                          </td>

                          {/* Stage */}
                          <td className="py-4 px-6 text-slate-600">
                            {c.stage}
                          </td>

                          {/* Status Badge */}
                          <td className="py-4 px-6">
                            {isComplete ? (
                              <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-[11px] font-semibold bg-emerald-50 text-emerald-700 border border-emerald-200/80 shadow-2xs">
                                <svg className="w-3.5 h-3.5 text-emerald-600" fill="none" stroke="currentColor" strokeWidth={2.5} viewBox="0 0 24 24">
                                  <path strokeLinecap="round" strokeLinejoin="round" d="M5 13l4 4L19 7" />
                                </svg>
                                <span>Complete</span>
                              </span>
                            ) : (
                              <span className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-[11px] font-semibold bg-blue-50 text-blue-700 border border-blue-200/80 shadow-2xs">
                                <span className="w-1.5 h-1.5 rounded-full bg-blue-600 animate-pulse"></span>
                                <span>In progress</span>
                              </span>
                            )}
                          </td>
                        </tr>
                      );
                    })
                  )}
                </tbody>
              </table>
            </div>

            {/* Card Footer */}
            <div className="p-4 px-6 bg-slate-50/60 border-t border-slate-100 flex items-center justify-between text-xs text-slate-500">
              <div>
                Showing {cases.length} {cases.length === 1 ? "record" : "records"}
              </div>
              {firstCaseId && firstCaseRef && (
                <div>
                  <Link
                    href={`/cases/${firstCaseId}`}
                    className="font-semibold text-blue-700 hover:text-blue-900 inline-flex items-center gap-1 group transition"
                  >
                    <span>Open {firstCaseRef}</span>
                    <span className="group-hover:translate-x-0.5 transition-transform">→</span>
                  </Link>
                </div>
              )}
            </div>
          </div>

          {/* Automatic completion note */}
          <div className="bg-[#eff6ff] border border-blue-200/80 rounded-2xl p-5">
            <div className="text-xs font-bold text-blue-900">
              Automatic completion
            </div>
            <p className="text-xs text-blue-800/80 mt-1 leading-relaxed font-normal">
              A case completes when all required documents are approved. Optional documents do not block completion.
            </p>
          </div>
        </div>
      </div>
    </WorkspaceLayout>
  );
}

export default function CasesPage() {
  return (
    <RoleGuard allowedRoles={["Administrator", "OnboardingManager"]}>
      <Suspense
        fallback={
          <div className="min-h-screen bg-[#f4f7f9] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
            Loading Onboarding Cases...
          </div>
        }
      >
        <CasesContent />
      </Suspense>
    </RoleGuard>
  );
}
