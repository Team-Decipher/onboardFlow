export interface UploadDocumentResponse {
  documentId: string;
  versionNumber: number;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedAt: string;
  routed?: boolean;
  itemStatus?: string | null;
  approvalStepId?: string | null;
  routingWarning?: string | null;
}

export interface CaseDocumentListItem {
  documentId: string;
  checklistItemId: string;
  currentVersionNumber: number;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedAt: string;
  uploadedBy: string;
}

export interface DocumentVersionHistoryItem {
  versionId: string;
  versionNumber: number;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedAt: string;
  uploadedBy: string;
  isCurrent: boolean;
  uploadedByName?: string | null;
}

export class DocumentUploadError extends Error {
  readonly status: number;
  readonly code?: string;

  constructor(message: string, status: number, code?: string) {
    super(message);
    this.name = "DocumentUploadError";
    this.status = status;
    this.code = code;
  }
}
