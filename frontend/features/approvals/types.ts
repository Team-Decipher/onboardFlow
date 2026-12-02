export interface ReviewerQueueSummary {
  pendingCount: number;
  dueTodayCount: number;
  overdueCount: number;
  oldestOverdueDays: number;
  completedThisWeekCount: number;
}

export interface ReviewerQueueItem {
  approvalStepId: string;
  caseId: string;
  caseCode: string;
  clientOrganisationName: string;
  checklistItemId: string;
  checklistItemName: string;
  documentId?: string | null;
  documentVersionId?: string | null;
  fileName: string;
  versionNumber: number;
  stageName: string;
  sequenceOrder: number;
  uploadedAt: string;
  uploadedByName: string;
  dueDate?: string | null;
  isOverdue: boolean;
  status: string;
}

export interface ReviewerQueueResponse {
  summary: ReviewerQueueSummary;
  items: ReviewerQueueItem[];
}

export interface ReviewTaskDetail {
  approvalStepId: string;
  caseId: string;
  caseCode: string;
  clientOrganisationName: string;
  checklistItemId: string;
  checklistItemName: string;
  documentId?: string | null;
  documentVersionId?: string | null;
  fileName: string;
  versionNumber: number;
  uploadedAt: string;
  uploadedByName: string;
  stageName: string;
  stepNumber: number;
  totalSteps: number;
  assignedReviewerName: string;
  dueDate?: string | null;
  isOverdue: boolean;
  status: string;
  checklistItemStatus?: string;
  decisionComment?: string | null;
  reviewedAtUtc?: string | null;
  checklistInstructions: string;
}

export interface RejectDocumentResponse {
  approvalStepId: string;
  documentId?: string | null;
  caseId: string;
  checklistItemId: string;
  stepStatus: string;
  checklistItemStatus: string;
  rejectionComment: string;
  rejectedById: string;
  rejectedByName: string;
  rejectedAtUtc: string;
}
