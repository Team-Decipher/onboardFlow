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
  stepName?: string;
  sequenceOrder: number;
  totalSteps?: number;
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
  stepName?: string;
  nextStepName?: string | null;
  stepNumber: number;
  totalSteps: number;
  assignedReviewerName: string;
  dueDate?: string | null;
  isOverdue: boolean;
  status: string;
  checklistItemStatus?: string;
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

export interface ReturnForCorrectionResponse {
  approvalStepId: string;
  documentId?: string | null;
  caseId: string;
  checklistItemId: string;
  stepStatus: string;
  checklistItemStatus: string;
  reason: string;
  returnedById: string;
  returnedByName: string;
  returnedAtUtc: string;
}

export interface NextApprovalStepInfo {
  approvalStepId: string;
  stepNumber: number;
  totalSteps: number;
  stepName: string;
  reviewerId: string;
  reviewerName: string;
  dueDate?: string | null;
}

export interface ApproveStepResponse {
  approvalStepId: string;
  checklistItemId: string;
  onboardingCaseId: string;
  stepStatus: string;
  checklistItemStatus: string;
  itemStatus?: string;
  isFinalApproval?: boolean;
  caseCompleted?: boolean;
  caseCompletionPercentage?: number;
  nextStep?: NextApprovalStepInfo | null;
  approvedByUserId: string;
  approvedAtUtc: string;
  comment?: string | null;
  message: string;
}

export interface RejectApprovalStepResponse {
  approvalStepId: string;
  documentId?: string | null;
  documentVersionId?: string | null;
  caseId: string;
  checklistItemId: string;
  stepStatus: string;
  itemStatus: string;
  checklistItemStatus: string;
  stoppedAtStep: number;
  reason: string;
  comment?: string | null;
  rejectedById: string;
  rejectedByName: string;
  rejectedAtUtc: string;
}

export interface ChecklistItemApprovalStep {
  id: string;
  sequenceOrder: number;
  stepName: string;
  reviewerId: string;
  reviewerName: string;
  dueInDays: number;
}

export interface EligibleReviewer {
  id: string;
  fullName: string;
  email: string;
}

export interface ChecklistItemApprovalWorkflow {
  itemId: string;
  documentName: string;
  checklistId: string;
  checklistName: string;
  steps: ChecklistItemApprovalStep[];
  eligibleReviewers: EligibleReviewer[];
}

export interface ChecklistItemApprovalStepInput {
  sequenceOrder: number;
  stepName: string;
  reviewerId: string;
  dueInDays: number;
}

export interface ChecklistTemplateSummary {
  id: string;
  name: string;
  version: string;
  description?: string;
  associatedClientTypeId?: string | null;
  associatedClientTypeName?: string | null;
  requiredCount: number;
  optionalCount: number;
}

export interface ChecklistTemplateItemSummary {
  id: string;
  checklistTemplateId: string;
  documentName: string;
  isRequired: boolean;
  assignedReviewerId?: string | null;
  assignedReviewerName?: string | null;
  dueDays?: number | null;
  dueDate?: string | null;
  isOverdue?: boolean;
  orderIndex: number;
  approvalSteps?: ChecklistItemApprovalStep[];
  approvalStepSummary?: string[];
}

export interface SetStepDueDateResponse {
  approvalStepId: string;
  onboardingCaseId: string;
  caseChecklistItemId: string;
  previousDueDate?: string | null;
  dueDate: string;
  updatedAtUtc: string;
}
