import {
  ALLOWED_FILE_TYPE_LABELS,
  MAX_UPLOAD_FILE_SIZE_LABEL,
} from "./allowedFileTypes";
import {
  CaseDocumentListItem,
  DocumentUploadError,
  DocumentVersionHistoryItem,
  UploadDocumentResponse,
} from "./types";

const getApiUrl = () =>
  process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

const getToken = () =>
  typeof window !== "undefined"
    ? localStorage.getItem("onboardflow_token")
    : null;

export async function deleteDocument(caseId: string, documentId: string, reason: string) {
  const token = getToken();
  const response = await fetch(
    `${getApiUrl()}/api/cases/${encodeURIComponent(caseId)}/documents/${encodeURIComponent(documentId)}`,
    {
      method: "DELETE",
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: JSON.stringify({ reason: reason.trim() }),
    }
  );
  if (!response.ok) {
    if (response.status === 401) throw new Error("Your session has expired. Please sign in again.");
    if (response.status === 403) throw new Error("You do not have permission to delete documents.");
    const problem = await response.json().catch(() => null);
    throw new Error(problem?.detail || "Could not delete the document. Please try again.");
  }
}

export function mapDocumentErrorMessage(
  code?: string,
  serverDetail?: string,
  status?: number
): string {
  switch (code) {
    case "file_empty":
      return "The selected file is empty.";
    case "file_missing":
      return "Please select a file to upload.";
    case "file_too_large":
      return (
        serverDetail ||
        `File size exceeds the maximum allowed limit of ${MAX_UPLOAD_FILE_SIZE_LABEL}.`
      );
    case "request_too_large":
      return (
        serverDetail ||
        `This file is too large to upload. Maximum allowed file size is ${MAX_UPLOAD_FILE_SIZE_LABEL}.`
      );
    case "document_version_changed":
      return "The submission has changed. Return to your documents to see the latest version.";
    case "document_not_replaceable":
      return "This document no longer needs correction. Return to your documents to see its status.";
    case "document_exists":
      return "A document was already uploaded for this item.";
    case "unsupported_file_type":
      return (
        serverDetail ||
        `Unsupported file type. Allowed formats: ${ALLOWED_FILE_TYPE_LABELS}.`
      );
    case "file_rejected":
      return serverDetail || "The selected file was rejected by the server.";
    default:
      if (status === 413) {
        return (
          serverDetail ||
          `This file is too large to upload. Maximum allowed file size is ${MAX_UPLOAD_FILE_SIZE_LABEL}.`
        );
      }
      if (status === 401 || status === 403) {
        return "You do not have permission to upload to this case.";
      }
      if (status === 404) {
        return "Case or checklist item was not found.";
      }
      return serverDetail || "Upload failed. Please try again.";
  }
}

export function uploadDocumentWithProgress(
  caseId: string,
  itemId: string,
  file: File,
  onProgress?: (percent: number) => void,
  expectedVersion?: number
): Promise<UploadDocumentResponse> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    const url = `${getApiUrl()}/api/cases/${encodeURIComponent(
      caseId
    )}/checklist-items/${encodeURIComponent(itemId)}/documents`;

    xhr.open("POST", url, true);

    const token = getToken();
    if (token) {
      xhr.setRequestHeader("Authorization", `Bearer ${token}`);
    }

    xhr.upload.onprogress = (event) => {
      if (event.lengthComputable && onProgress) {
        const pct = Math.round((event.loaded / event.total) * 100);
        onProgress(pct);
      }
    };

    xhr.onload = () => {
      let body: Record<string, unknown> | null = null;
      try {
        body = xhr.responseText ? JSON.parse(xhr.responseText) : null;
      } catch {
        body = null;
      }

      if (xhr.status >= 200 && xhr.status < 300 && body) {
        resolve(body as unknown as UploadDocumentResponse);
        return;
      }

      const code = typeof body?.code === "string" ? body.code : undefined;
      const detail =
        typeof body?.detail === "string" ? body.detail : undefined;
      const message = mapDocumentErrorMessage(code, detail, xhr.status);
      reject(new DocumentUploadError(message, xhr.status, code));
    };

    xhr.onerror = () => {
      reject(
        new DocumentUploadError(
          "Network error while uploading. Please check your connection and retry.",
          0
        )
      );
    };

    const formData = new FormData();
    formData.append("file", file);
    if (expectedVersion !== undefined) {
      formData.append("expectedVersion", String(expectedVersion));
    }
    xhr.send(formData);
  });
}

export async function listCaseDocuments(
  caseId: string,
  signal?: AbortSignal
): Promise<CaseDocumentListItem[]> {
  const token = getToken();
  const res = await fetch(
    `${getApiUrl()}/api/cases/${encodeURIComponent(caseId)}/documents`,
    {
      headers: token ? { Authorization: `Bearer ${token}` } : {},
      signal,
    }
  );

  if (!res.ok) {
    throw new Error(`Failed to load documents (HTTP ${res.status}).`);
  }

  return (await res.json()) as CaseDocumentListItem[];
}

export async function getDocumentVersionHistory(
  caseId: string,
  documentId: string,
  signal?: AbortSignal
): Promise<DocumentVersionHistoryItem[]> {
  const token = getToken();
  const res = await fetch(
    `${getApiUrl()}/api/cases/${encodeURIComponent(caseId)}/documents/${encodeURIComponent(documentId)}/versions`,
    {
      headers: token ? { Authorization: `Bearer ${token}` } : {},
      cache: "no-store",
      signal,
    }
  );

  if (res.status === 401) {
    throw new DocumentUploadError(
      "Your session has expired. Please sign in again.",
      res.status
    );
  }
  if (res.status === 403) {
    throw new DocumentUploadError(
      "You do not have permission to view this document's version history.",
      res.status
    );
  }
  if (res.status === 404) {
    throw new DocumentUploadError("Document version history was not found.", res.status);
  }
  if (!res.ok) {
    throw new DocumentUploadError(
      `Failed to load version history (HTTP ${res.status}).`,
      res.status
    );
  }

  return (await res.json()) as DocumentVersionHistoryItem[];
}

export async function downloadCaseDocument(
  caseId: string,
  documentId: string,
  fileName: string,
  version?: number
): Promise<void> {
  const token = getToken();
  const url = new URL(
    `${getApiUrl()}/api/cases/${encodeURIComponent(caseId)}/documents/${encodeURIComponent(documentId)}/download`
  );
  if (version !== undefined) url.searchParams.set("version", String(version));

  const response = await fetch(url, {
    headers: token ? { Authorization: `Bearer ${token}` } : {},
    cache: "no-store",
  });
  if (response.status === 401 || response.status === 403) {
    throw new Error("You do not have permission to download this document.");
  }
  if (response.status === 404) {
    throw new Error("This document version is unavailable.");
  }
  if (!response.ok) {
    throw new Error("Download failed. Please try again.");
  }

  const objectUrl = URL.createObjectURL(await response.blob());
  const link = document.createElement("a");
  link.href = objectUrl;
  link.download = fileName || "document";
  document.body.appendChild(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
}
