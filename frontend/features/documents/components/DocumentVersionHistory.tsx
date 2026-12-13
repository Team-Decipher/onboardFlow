"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { getDocumentVersionHistory } from "../api";
import { DocumentVersionHistoryItem } from "../types";
import { DocumentDownloadButton } from "./DocumentDownloadButton";

interface DocumentVersionHistoryProps {
  caseId: string;
  documentId: string;
  currentVersionNumber?: number;
  variant?: "dark" | "light";
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function formatUploadedAt(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString();
}

export function DocumentVersionHistory({
  caseId,
  documentId,
  currentVersionNumber,
  variant = "light",
}: DocumentVersionHistoryProps) {
  const [expanded, setExpanded] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [versions, setVersions] = useState<DocumentVersionHistoryItem[] | null>(
    null
  );
  const abortRef = useRef<AbortController | null>(null);
  const expandedRef = useRef(expanded);
  const prevDocKeyRef = useRef(`${caseId}:${documentId}`);
  const prevVersionRef = useRef(currentVersionNumber);

  useEffect(() => {
    expandedRef.current = expanded;
  }, [expanded]);

  const loadHistory = useCallback(async () => {
    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    setLoading(true);
    setError(null);
    try {
      const data = await getDocumentVersionHistory(
        caseId,
        documentId,
        controller.signal
      );
      if (!controller.signal.aborted) {
        setVersions(data);
      }
    } catch (err) {
      if (controller.signal.aborted) return;
      setError(
        err instanceof Error
          ? err.message
          : "Could not load version history. Please try again."
      );
    } finally {
      if (!controller.signal.aborted) {
        setLoading(false);
      }
    }
  }, [caseId, documentId]);

  useEffect(() => {
    const docKey = `${caseId}:${documentId}`;
    if (prevDocKeyRef.current !== docKey) {
      prevDocKeyRef.current = docKey;
      prevVersionRef.current = currentVersionNumber;
      abortRef.current?.abort();
      setExpanded(false);
      setVersions(null);
      setError(null);
      setLoading(false);
      return;
    }

    if (prevVersionRef.current !== currentVersionNumber) {
      prevVersionRef.current = currentVersionNumber;
      abortRef.current?.abort();
      setVersions(null);
      setError(null);
      if (expandedRef.current) {
        void loadHistory();
      } else {
        setLoading(false);
      }
    }
  }, [caseId, documentId, currentVersionNumber, loadHistory]);

  useEffect(() => {
    return () => {
      abortRef.current?.abort();
    };
  }, []);

  const handleToggle = () => {
    const next = !expanded;
    setExpanded(next);
    if (next && versions === null && !loading) {
      void loadHistory();
    }
  };

  const isDark = variant === "dark";

  const toggleClass = isDark
    ? "text-xs font-medium text-cyan-300 hover:text-cyan-200 underline-offset-2 hover:underline"
    : "text-xs font-medium text-teal-700 hover:text-teal-800 underline-offset-2 hover:underline";

  const panelClass = isDark
    ? "mt-2 rounded-xl border border-[#1a4954] bg-[#0a2126] p-3 text-slate-200"
    : "mt-2 rounded-xl border border-slate-200 bg-slate-50 p-3 text-slate-700";

  const rowClass = (isCurrent: boolean) =>
    isDark
      ? isCurrent
        ? "flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-lg border border-cyan-700/50 bg-[#10323a] px-3 py-2"
        : "flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-lg border border-[#18434d] bg-[#0d272d] px-3 py-2"
      : isCurrent
      ? "flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-lg border border-teal-200 bg-teal-50/60 px-3 py-2"
      : "flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-lg border border-slate-200 bg-white px-3 py-2";

  const currentBadgeClass = isDark
    ? "inline-flex items-center rounded-full bg-cyan-900/70 border border-cyan-500/40 px-2 py-0.5 text-[10px] font-semibold text-cyan-200"
    : "inline-flex items-center rounded-full bg-teal-100 border border-teal-200 px-2 py-0.5 text-[10px] font-semibold text-teal-800";

  const previousBadgeClass = isDark
    ? "inline-flex items-center rounded-full bg-slate-800/80 border border-slate-700 px-2 py-0.5 text-[10px] font-medium text-slate-300"
    : "inline-flex items-center rounded-full bg-slate-100 border border-slate-200 px-2 py-0.5 text-[10px] font-medium text-slate-600";

  const mutedTextClass = isDark ? "text-slate-400" : "text-slate-500";
  const fileNameClass = isDark ? "text-slate-100" : "text-slate-900";
  const retryClass = isDark
    ? "rounded-md border border-red-600/60 bg-red-950/60 px-2.5 py-1 text-xs font-semibold text-red-200 hover:bg-red-900/70"
    : "rounded-md border border-red-300 bg-white px-2.5 py-1 text-xs font-semibold text-red-700 hover:bg-red-50";

  return (
    <div className="mt-1">
      <button
        type="button"
        onClick={handleToggle}
        aria-expanded={expanded}
        className={toggleClass}
      >
        {expanded ? "Hide version history" : "Version history"}
      </button>

      {expanded && (
        <div className={panelClass} role="region" aria-label="Document version history">
          {loading && (
            <p className={`text-xs ${mutedTextClass}`}>Loading version history…</p>
          )}

          {!loading && error && (
            <div role="alert" className="flex flex-wrap items-center justify-between gap-2 text-xs text-red-500">
              <span>{error}</span>
              <button type="button" onClick={() => void loadHistory()} className={retryClass}>
                Retry
              </button>
            </div>
          )}

          {!loading && !error && versions && versions.length === 0 && (
            <p className={`text-xs ${mutedTextClass}`}>No versions available.</p>
          )}

          {!loading && !error && versions && versions.length > 0 && (
            <ul className="space-y-2">
              {versions.map((v) => {
                const uploaderDisplay = v.uploadedByName?.trim() || "Unknown user";
                return (
                  <li key={v.versionId} className={rowClass(v.isCurrent)}>
                    <div className="min-w-0 space-y-0.5">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className={`text-xs font-semibold ${fileNameClass}`}>
                          v{v.versionNumber}
                        </span>
                        <span className={`text-xs truncate ${fileNameClass}`}>
                          {v.fileName}
                        </span>
                        <span className={v.isCurrent ? currentBadgeClass : previousBadgeClass}>
                          {v.isCurrent ? "Current" : "Previous"}
                        </span>
                      </div>
                      <p className={`text-[11px] ${mutedTextClass}`}>
                        {formatBytes(v.sizeBytes)} &middot; Uploaded {formatUploadedAt(v.uploadedAt)} &middot; By {uploaderDisplay}
                      </p>
                    </div>

                    <div className="shrink-0">
                      <DocumentDownloadButton
                        caseId={caseId}
                        documentId={documentId}
                        fileName={v.fileName}
                        version={v.versionNumber}
                      />
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}
