"use client";

import { useState } from "react";
import { downloadCaseDocument } from "../api";

interface DocumentDownloadButtonProps {
  caseId: string;
  documentId: string;
  fileName: string;
  version?: number;
}

export function DocumentDownloadButton({
  caseId,
  documentId,
  fileName,
  version,
}: DocumentDownloadButtonProps) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function download() {
    setBusy(true);
    setError(null);
    try {
      await downloadCaseDocument(caseId, documentId, fileName, version);
    } catch (error) {
      setError(error instanceof Error ? error.message : "Download failed.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="inline-flex flex-col items-start sm:items-end">
      <button
        type="button"
        disabled={busy}
        onClick={download}
        aria-label={
          fileName
            ? version !== undefined
              ? `Download ${fileName} (version ${version})`
              : `Download ${fileName}`
            : version !== undefined
            ? `Download document (version ${version})`
            : "Download document"
        }
        className="rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-semibold text-slate-800 hover:bg-slate-100 disabled:opacity-50"
      >
        {busy ? "Downloading…" : "Download"}
      </button>
      {error && <p role="alert" className="mt-1 text-xs text-red-500">{error}</p>}
    </div>
  );
}
