"use client";

import React, { useEffect, useState } from "react";
import Link from "next/link";
import { DocumentDownloadButton } from "@/features/documents/components/DocumentDownloadButton";
import { DocumentVersionHistory } from "@/features/documents/components/DocumentVersionHistory";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { useAuth } from "@/features/auth/hooks/useAuth";
import { ALLOWED_FILE_TYPE_LABELS } from "@/features/documents/allowedFileTypes";
import { listCaseDocuments } from "@/features/documents/api";
import { CaseDocumentListItem } from "@/features/documents/types";
import {
  OnboardingCaseDetail,
  OnboardingCaseListResponse,
  OnboardingCaseSummary,
} from "@/features/onboarding/types/onboarding.types";

interface LoadedCase {
  id: string;
  items: OnboardingCaseDetail["items"];
  documents: CaseDocumentListItem[];
}

export default function ClientDocumentsPage() {
  const { token, user } = useAuth();
  const clientToken = user?.role === "Client" ? token : null;
  const [cases, setCases] = useState<OnboardingCaseSummary[] | null>(null);
  const [selectedCaseId, setSelectedCaseId] = useState("");
  const [loadedCase, setLoadedCase] = useState<LoadedCase | null>(null);
  const [casesError, setCasesError] = useState<string | null>(null);
  const [caseError, setCaseError] = useState<{ id: string; message: string } | null>(null);
  const [caseAttempt, setCaseAttempt] = useState(0);
  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    if (!clientToken) return;
    const controller = new AbortController();
    const loadCases = async () => {
      try {
        const headers = { Authorization: `Bearer ${clientToken}` };
        const data: OnboardingCaseSummary[] = [];
        let page = 1;
        let totalPages = 1;

        do {
          const response = await fetch(`${apiUrl}/api/onboarding/cases?page=${page}&pageSize=100`, {
            headers,
            signal: controller.signal,
          });
          if (!response.ok) throw new Error("Could not load your onboarding cases.");
          const result = (await response.json()) as OnboardingCaseListResponse | OnboardingCaseSummary[];
          if (Array.isArray(result)) {
            data.push(...result);
            break;
          }
          data.push(...result.items);
          totalPages = result.totalPages;
          page++;
        } while (page <= totalPages);

        if (controller.signal.aborted) return;
        const requested = new URLSearchParams(window.location.search).get("caseId");
        setCases(data);
        setSelectedCaseId(data.find((item) => item.id === requested)?.id ?? data[0]?.id ?? "");
      } catch {
        if (!controller.signal.aborted) setCasesError("Could not load your onboarding cases.");
      }
    };

    void loadCases();
    return () => controller.abort();
  }, [apiUrl, clientToken]);

  useEffect(() => {
    if (!clientToken || !selectedCaseId) return;
    const controller = new AbortController();

    const loadCase = async () => {
      try {
        const headers = { Authorization: `Bearer ${clientToken}` };
        const [response, documents] = await Promise.all([
          fetch(`${apiUrl}/api/onboarding/cases/${encodeURIComponent(selectedCaseId)}`, {
            headers,
            signal: controller.signal,
          }),
          listCaseDocuments(selectedCaseId, controller.signal),
        ]);
        if (!response.ok) throw new Error("Could not load the checklist.");
        const detail = (await response.json()) as OnboardingCaseDetail;
        if (!controller.signal.aborted) {
          setLoadedCase({ id: selectedCaseId, items: detail.items, documents });
        }
      } catch {
        if (!controller.signal.aborted) {
          setCaseError({ id: selectedCaseId, message: "Could not load requested documents for this case." });
        }
      }
    };

    void loadCase();
    return () => controller.abort();
  }, [apiUrl, clientToken, selectedCaseId, caseAttempt]);

  const activeCase = loadedCase?.id === selectedCaseId ? loadedCase : null;
  const caseItems = activeCase?.items ?? [];
  const uploadedDocs = activeCase?.documents ?? [];
  const activeCaseError = caseError?.id === selectedCaseId ? caseError.message : null;
  const loading = !casesError && !activeCaseError && (!cases || (!!selectedCaseId && !activeCase));

  function selectCase(caseId: string) {
    setLoadedCase(null);
    setCaseError(null);
    setSelectedCaseId(caseId);
    const url = new URL(window.location.href);
    url.searchParams.set("caseId", caseId);
    window.history.replaceState(null, "", url);
  }

  const docsByItemId = new Map(
    uploadedDocs.map((d) => [d.checklistItemId, d])
  );

  return (
    <RoleGuard allowedRoles={["Client"]} loginPath="/client/login">
      <WorkspaceLayout breadcrumb="Your documents">
        <div className="max-w-4xl mx-auto space-y-6">
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
            <div>
              <h1 className="text-2xl font-bold text-slate-900">
                Your Documents
              </h1>
              <p className="text-sm text-slate-600 mt-1">
                View and submit documents requested for your onboarding case.
                Allowed formats: {ALLOWED_FILE_TYPE_LABELS}.
              </p>
            </div>
            {cases && cases.length > 1 && (
              <select
                aria-label="Onboarding case"
                value={selectedCaseId}
                onChange={(e) => selectCase(e.target.value)}
                className="rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm text-slate-800"
              >
                {cases.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.referenceCode || c.id}
                  </option>
                ))}
              </select>
            )}
          </div>

          {loading && (
            <p className="text-sm text-slate-500">Loading checklist items...</p>
          )}

          {casesError && (
            <div className="rounded-xl bg-red-50 border border-red-200 p-4 text-sm text-red-700">
              <span role="alert">{casesError}</span>{" "}
              <button type="button" className="font-semibold underline" onClick={() => window.location.reload()}>
                Retry
              </button>
            </div>
          )}

          {activeCaseError && (
            <div className="rounded-xl bg-red-50 border border-red-200 p-4 text-sm text-red-700">
              <span role="alert">{activeCaseError}</span>{" "}
              <button
                type="button"
                className="font-semibold underline"
                onClick={() => {
                  setCaseError(null);
                  setCaseAttempt((attempt) => attempt + 1);
                }}
              >
                Retry
              </button>
            </div>
          )}

          {!loading && !casesError && !activeCaseError && caseItems.length === 0 && (
            <div className="rounded-2xl bg-[#0d272d] text-slate-200 p-6 text-sm">
              {selectedCaseId ? "No documents have been requested for this case." : "You have no onboarding cases."}
            </div>
          )}

          <div className="space-y-3">
            {caseItems.map((item) => {
              const doc = docsByItemId.get(item.id);
              const normalizedStatus = item.status.trim().toLowerCase();
              const isRejected = normalizedStatus === "rejected";
              const isNeedsCorrection =
                normalizedStatus === "needs correction" ||
                normalizedStatus === "needscorrection";
              const canUploadCorrection = isRejected || isNeedsCorrection;
              const rejectionComment =
                item.rejectionComment ||
                item.currentApprovalStep?.decisionComment ||
                null;
              const reviewerName =
                item.rejectionReviewerName ||
                item.currentApprovalStep?.reviewerName;

              return (
                <div
                  key={item.id}
                  className="rounded-2xl bg-[#0d272d] border border-[#18434d] p-4 sm:p-5 text-white grid grid-cols-[auto_1fr] items-start justify-items-start gap-3 sm:grid-cols-[minmax(0,1fr)_auto_auto] sm:items-center"
                >
                  <div className="col-span-2 space-y-1.5 sm:col-span-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="font-semibold text-sm sm:text-base">
                        {item.documentName}
                      </span>
                      <span className="text-[11px] px-2 py-0.5 rounded-full bg-[#143d46] text-cyan-300">
                        {item.isRequired ? "Required" : "Optional"}
                      </span>
                      {isNeedsCorrection && (
                        <span className="text-[11px] font-semibold px-2.5 py-0.5 rounded-full bg-amber-950/80 border border-amber-600/60 text-amber-200">
                          Needs correction
                        </span>
                      )}
                      {isRejected && (
                        <span className="text-[11px] font-semibold px-2.5 py-0.5 rounded-full bg-red-950/80 border border-red-600/60 text-red-200">
                          Rejected
                        </span>
                      )}
                    </div>
                    {item.dueDateDisplay && (
                      <p className="text-xs text-slate-300">Due {item.dueDateDisplay}</p>
                    )}
                    {doc ? (
                      <>
                        <p
                          className={`text-xs ${
                            canUploadCorrection ? "text-amber-200" : "text-emerald-300"
                          }`}
                        >
                          Uploaded: {doc.fileName} (v{doc.currentVersionNumber})
                        </p>
                        <DocumentVersionHistory
                          caseId={selectedCaseId}
                          documentId={doc.documentId}
                          currentVersionNumber={doc.currentVersionNumber}
                          variant="dark"
                        />
                      </>
                    ) : (
                      <p className="text-xs text-slate-400">
                        Not uploaded yet
                      </p>
                    )}
                    {canUploadCorrection && rejectionComment && (
                      <div className="rounded-xl bg-amber-950/60 border border-amber-700/60 px-3 py-2 text-xs text-amber-100">
                        <span className="font-semibold">
                          Reviewer feedback
                          {reviewerName ? ` (${reviewerName})` : ""}
                          {item.rejectionReviewedAtUtc
                            ? ` · ${new Date(item.rejectionReviewedAtUtc).toLocaleDateString()}`
                            : ""}
                          :{" "}
                        </span>
                        <span>{rejectionComment}</span>
                      </div>
                    )}
                  </div>

                  {canUploadCorrection && !doc ? (
                    <span className="text-xs text-amber-200">Document version unavailable</span>
                  ) : canUploadCorrection && doc ? (
                    <Link
                      href={`/client/documents/upload?caseId=${encodeURIComponent(
                        selectedCaseId
                      )}&itemId=${encodeURIComponent(
                        item.id
                      )}&itemName=${encodeURIComponent(
                        item.documentName
                      )}&correction=true&version=${doc.currentVersionNumber}`}
                      className="px-4 py-2 rounded-xl bg-amber-500 hover:bg-amber-400 text-slate-950 text-xs font-semibold text-center transition-colors shrink-0"
                    >
                      Upload Corrected Document
                    </Link>
                  ) : doc ? (
                    <span className="text-xs font-semibold text-emerald-300 px-3 py-1.5 rounded-lg bg-emerald-950/60 border border-emerald-700/50 self-start sm:self-center shrink-0">
                      {item.status === "Approved"
                        ? "Approved"
                        : normalizedStatus === "in review" || normalizedStatus === "inreview"
                        ? "In review"
                        : "Submitted"}
                    </span>
                  ) : (
                    <Link
                      href={`/client/documents/upload?caseId=${encodeURIComponent(
                        selectedCaseId
                      )}&itemId=${encodeURIComponent(
                        item.id
                      )}&itemName=${encodeURIComponent(item.documentName)}`}
                      className="px-4 py-2 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 text-xs font-semibold text-center transition-colors shrink-0"
                    >
                      Upload document
                    </Link>
                  )}
                  {doc && (
                    <DocumentDownloadButton
                      key={doc.documentId}
                      caseId={selectedCaseId}
                      documentId={doc.documentId}
                      fileName={doc.fileName}
                      version={doc.currentVersionNumber}
                    />
                  )}
                </div>
              );
            })}
          </div>
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}
