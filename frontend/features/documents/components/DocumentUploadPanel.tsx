"use client";

import React, { useRef, useState } from "react";
import {
  ALLOWED_FILE_INPUT_ACCEPT,
  ALLOWED_FILE_TYPE_LABELS,
  MAX_UPLOAD_FILE_SIZE_LABEL,
  validateClientSelectedFile,
} from "../allowedFileTypes";
import { uploadDocumentWithProgress } from "../api";
import { DocumentUploadError, UploadDocumentResponse } from "../types";

type UploadState = "empty" | "selected" | "uploading" | "success" | "error";

interface DocumentUploadPanelProps {
  caseId: string;
  itemId: string;
  itemName?: string;
  isCorrectionUpload?: boolean;
  expectedVersion?: number;
  onSuccess?: (response: UploadDocumentResponse) => void;
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export function DocumentUploadPanel({
  caseId,
  itemId,
  itemName,
  isCorrectionUpload = false,
  expectedVersion,
  onSuccess,
}: DocumentUploadPanelProps) {
  const inputRef = useRef<HTMLInputElement | null>(null);
  const [state, setState] = useState<UploadState>("empty");
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [progress, setProgress] = useState<number>(0);
  const [errorMessage, setErrorMessage] = useState<string>("");
  const [errorCode, setErrorCode] = useState<string | undefined>(undefined);
  const [uploadedDoc, setUploadedDoc] = useState<UploadDocumentResponse | null>(
    null
  );
  const [isDragging, setIsDragging] = useState(false);

  const handleFileChosen = (file: File | null) => {
    if (!file || state === "uploading" || state === "success") return;
    const clientValidation = validateClientSelectedFile(file);
    if (!clientValidation.valid) {
      setSelectedFile(null);
      setUploadedDoc(null);
      setProgress(0);
      setErrorCode(clientValidation.code);
      setErrorMessage(clientValidation.message);
      setState("error");
      if (inputRef.current) {
        inputRef.current.value = "";
      }
      return;
    }

    setSelectedFile(file);
    setErrorCode(undefined);
    setErrorMessage("");
    setUploadedDoc(null);
    setProgress(0);
    setState("selected");
  };

  const handleDrop = (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setIsDragging(false);
    const file = e.dataTransfer.files?.[0] ?? null;
    handleFileChosen(file);
  };

  const handleUpload = async () => {
    if (!selectedFile) return;
    setState("uploading");
    setErrorCode(undefined);
    setErrorMessage("");
    setUploadedDoc(null);
    setProgress(0);

    try {
      const response = await uploadDocumentWithProgress(
        caseId,
        itemId,
        selectedFile,
        setProgress,
        expectedVersion
      );
      setProgress(100);
      setUploadedDoc(response);
      setState("success");
      onSuccess?.(response);
    } catch (err) {
      const msg =
        err instanceof Error
          ? err.message
          : "Upload failed. Please try again.";
      setUploadedDoc(null);
      setErrorCode(err instanceof DocumentUploadError ? err.code : undefined);
      setErrorMessage(msg);
      setState("error");
    }
  };

  const handleReset = () => {
    setSelectedFile(null);
    setErrorCode(undefined);
    setErrorMessage("");
    setUploadedDoc(null);
    setProgress(0);
    setState("empty");
    if (inputRef.current) {
      inputRef.current.value = "";
    }
  };

  const hasStaleSubmission =
    errorCode === "document_version_changed" || errorCode === "document_not_replaceable";
  const documentsUrl = `/client/documents?caseId=${encodeURIComponent(caseId)}`;

  return (
    <div className="w-full max-w-2xl rounded-2xl bg-[#0d272d] border border-[#18434d] p-5 sm:p-7 text-slate-100 shadow-xl">
      <div className="mb-5">
        <p className="text-xs uppercase tracking-widest text-cyan-400 font-semibold">
          {isCorrectionUpload ? "Upload Corrected Document" : "Upload Document"}
        </p>
        <h2 className="text-lg sm:text-xl font-bold text-white mt-1">
          {itemName || "Checklist Document"}
        </h2>
        <p className="text-xs text-slate-400 mt-1">
          Files are encrypted in transit and stored in private storage.
        </p>
        <p className="text-xs text-cyan-300/90 mt-1 font-medium">
          Allowed formats: {ALLOWED_FILE_TYPE_LABELS} &middot; Max size:{" "}
          {MAX_UPLOAD_FILE_SIZE_LABEL}
        </p>
      </div>

      {/* Drop Zone */}
      <div
        role="region"
        aria-label="File drop zone"
        onDragOver={(e) => {
          e.preventDefault();
          setIsDragging(true);
        }}
        onDragLeave={() => setIsDragging(false)}
        onDrop={handleDrop}
        className={`rounded-xl border-2 border-dashed p-6 sm:p-8 text-center transition-colors ${
          isDragging
            ? "border-cyan-400 bg-[#12353d]"
            : "border-[#255763] bg-[#0a1f24] hover:border-cyan-500/70"
        }`}
      >
        <input
          ref={inputRef}
          type="file"
          accept={ALLOWED_FILE_INPUT_ACCEPT}
          aria-label="Choose file"
          className="hidden"
          onChange={(e) => handleFileChosen(e.target.files?.[0] ?? null)}
        />
        <p className="text-sm text-slate-200 font-medium">
          Drag and drop your file here
        </p>
        <p className="text-xs text-slate-400 mt-1 mb-4">
          or select a file from your device ({ALLOWED_FILE_TYPE_LABELS})
        </p>
        <button
          type="button"
          disabled={state === "uploading" || state === "success" || hasStaleSubmission}
          onClick={() => inputRef.current?.click()}
          className="px-4 py-2 rounded-lg bg-[#143d46] hover:bg-[#1a4f5b] text-cyan-200 text-xs font-semibold transition-colors disabled:opacity-50"
        >
          Browse files
        </button>
      </div>

      {/* Selected File Card */}
      {selectedFile && (
        <div className="mt-4 rounded-xl bg-[#0a1f24] border border-[#1a4650] p-4 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
          <div className="min-w-0">
            <p className="text-sm font-medium text-white truncate">
              {selectedFile.name}
            </p>
            <p className="text-xs text-slate-400 mt-0.5">
              {formatBytes(selectedFile.size)} &middot;{" "}
              {selectedFile.type || "application/octet-stream"}
            </p>
          </div>
          {state !== "uploading" && state !== "success" && (
            <button
              type="button"
              onClick={handleReset}
              className="text-xs text-slate-400 hover:text-white self-start sm:self-center"
            >
              Remove
            </button>
          )}
        </div>
      )}

      {/* Progress Bar */}
      {state === "uploading" && (
        <div className="mt-4" role="progressbar" aria-valuenow={progress} aria-valuemin={0} aria-valuemax={100}>
          <div className="flex justify-between text-xs text-slate-300 mb-1.5">
            <span>Uploading...</span>
            <span>{progress}%</span>
          </div>
          <div className="w-full h-2 rounded-full bg-[#0a1f24] overflow-hidden">
            <div
              className="h-full bg-cyan-400 transition-all duration-150"
              style={{ width: `${progress}%` }}
            />
          </div>
        </div>
      )}

      {/* Error Banner */}
      {state === "error" && errorMessage && (
        <div
          role="alert"
          className="mt-4 rounded-xl bg-red-950/60 border border-red-700/60 px-4 py-3 text-xs text-red-200 flex items-center justify-between gap-3"
        >
          <span>{errorMessage}</span>
          {hasStaleSubmission ? (
            <a href={documentsUrl} className="font-semibold underline shrink-0">View documents</a>
          ) : selectedFile &&
          errorCode !== "unsupported_file_type" &&
          errorCode !== "file_too_large" ? (
            <button
              type="button"
              onClick={handleUpload}
              className="px-3 py-1.5 rounded-lg bg-red-800/70 hover:bg-red-700 text-white font-semibold shrink-0"
            >
              Retry
            </button>
          ) : (
            <button
              type="button"
              onClick={handleReset}
              className="px-3 py-1.5 rounded-lg bg-red-800/70 hover:bg-red-700 text-white font-semibold shrink-0"
            >
              Choose another file
            </button>
          )}
        </div>
      )}

      {/* Success Banner */}
      {state === "success" && uploadedDoc && (
        <div className="mt-4 space-y-2.5">
          <div
            role="status"
            className="rounded-xl bg-emerald-950/60 border border-emerald-700/60 px-4 py-3 text-xs text-emerald-200"
          >
            <p className="font-semibold text-emerald-100">
              {isCorrectionUpload ? "Corrected document uploaded" : "Document uploaded"}{" "}
              (Version {uploadedDoc.versionNumber})
            </p>
            <p className="mt-1 text-emerald-300">
              {uploadedDoc.fileName} &middot; {formatBytes(uploadedDoc.sizeBytes)}
            </p>
            {uploadedDoc.routed && (
              <p className="mt-1.5 inline-flex items-center gap-1.5 px-2 py-0.5 rounded bg-[#eef2ff] text-[#4f46e5] font-medium">
                Routed to reviewer &middot; Status: {uploadedDoc.itemStatus || "In review"}
              </p>
            )}
          </div>

          {uploadedDoc.routingWarning && (
            <div
              role="alert"
              className="rounded-xl bg-amber-950/60 border border-amber-600/60 px-4 py-3 text-xs text-amber-200 flex items-start gap-2.5"
            >
              <svg className="w-4 h-4 text-amber-400 mt-0.5 shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M12 9v2m0 4h.01m-6.938 4h13.856c1.54 0 2.502-1.667 1.732-3L13.732 4c-.77-1.333-2.694-1.333-3.464 0L3.34 16c-.77 1.333.192 3 1.732 3z" />
              </svg>
              <div>
                <p className="font-semibold text-amber-100">Not routed for review</p>
                <p className="mt-0.5 text-amber-200">{uploadedDoc.routingWarning}</p>
              </div>
            </div>
          )}
        </div>
      )}

      {/* Action Footer */}
      <div className="mt-6 flex flex-col-reverse sm:flex-row sm:justify-end gap-3">
        <button
          type="button"
          disabled={!selectedFile || state === "uploading" || state === "success" || hasStaleSubmission}
          onClick={handleUpload}
          className="w-full sm:w-auto px-5 py-2.5 rounded-xl bg-cyan-500 hover:bg-cyan-400 text-slate-950 font-semibold text-sm transition-colors disabled:opacity-40 disabled:cursor-not-allowed"
        >
          {state === "uploading"
            ? "Uploading..."
            : isCorrectionUpload
            ? "Upload corrected document"
            : "Upload document"}
        </button>
      </div>
      {state === "success" && (
        <div className="mt-3 text-right">
          <a
            href={documentsUrl}
            className="text-xs font-semibold text-cyan-300 hover:text-cyan-200 underline"
          >
            View updated documents
          </a>
        </div>
      )}
    </div>
  );
}
