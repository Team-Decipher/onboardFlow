export interface OnboardingCaseSummary {
  id: string;
  referenceCode: string;
  clientOrganisationId: string;
  clientOrganisationName: string;
  clientTypeId: string;
  clientTypeName: string;
  ownerUserId: string;
  ownerName: string;
  ownerShortName: string;
  targetCompletionDate: string;
  dueDateDisplay: string;
  status: string;
  approvedCount: number;
  totalRequiredCount: number;
  progressPercentage: number;
  progressDisplay: string;
  createdAtUtc: string;
}

export interface CaseCounts {
  all: number;
  inProgress: number;
  completed: number;
}

export interface OnboardingCaseListResponse {
  items: OnboardingCaseSummary[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  counts: CaseCounts;
}

export interface ApprovalStep {
  id: string;
  caseChecklistItemId: string;
  onboardingCaseId: string;
  documentId?: string | null;
  documentVersionId?: string | null;
  documentVersionNumber: number;
  reviewerId: string;
  reviewerName: string;
  sequenceOrder: number;
  status: string;
  decisionComment?: string | null;
  reviewedAtUtc?: string | null;
  dueDate?: string | null;
  createdAtUtc: string;
  updatedAtUtc?: string | null;
}

export interface RouteDocumentResponse {
  routed: boolean;
  status: string;
  approvalStep?: ApprovalStep | null;
  warning?: string | null;
  alreadyRouted: boolean;
}

export interface OnboardingCaseItem {
  id: string;
  documentName: string;
  isRequired: boolean;
  orderIndex: number;
  status: string; // "Approved" | "In review" | "Needs correction" | "Rejected" | "Missing"
  assignedReviewerId?: string | null;
  reviewerName: string;
  hasAssignedReviewer?: boolean;
  dueDate?: string | null;
  dueDateDisplay: string;
  uploadedFileName?: string | null;
  documentId?: string | null;
  documentVersionId?: string | null;
  isUploaded?: boolean;
  isRouted?: boolean;
  isUnrouted?: boolean;
  routingWarning?: string | null;
  rejectionComment?: string | null;
  rejectionReviewerName?: string | null;
  rejectionReviewedAtUtc?: string | null;
  reviewedAtUtc?: string | null;
  currentApprovalStep?: ApprovalStep | null;
}

export interface CaseTimelineEvent {
  title: string;
  description: string;
  status: "Completed" | "Current" | "Pending";
  dateDisplay: string;
}

export interface CaseActivity {
  id: string;
  action: string;
  actor: string;
  details: string;
  timestampUtc: string;
  dateDisplay: string;
}

export interface ClientOrganisationBrief {
  id: string;
  name: string;
  category: string;
  contactName?: string | null;
  contactEmail?: string | null;
  phoneNumber?: string | null;
}

export interface ClientTypeBrief {
  id: string;
  name: string;
  defaultChecklistTemplateId?: string | null;
  defaultChecklistTemplateName?: string | null;
  defaultChecklistTemplateVersion?: string | null;
  requiredCount: number;
  optionalCount: number;
  previewItems: string[];
}

export interface CaseOwnerBrief {
  id: string;
  fullName: string;
  email: string;
  role: string;
}

export interface CaseFormOptions {
  organisations: ClientOrganisationBrief[];
  clientTypes: ClientTypeBrief[];
  owners: CaseOwnerBrief[];
}

export interface OnboardingCaseDetail {
  id: string;
  referenceCode: string;
  clientOrganisation: ClientOrganisationBrief;
  clientType: ClientTypeBrief;
  owner: CaseOwnerBrief;
  targetCompletionDate: string;
  dueDateDisplay: string;
  status: string;
  approvedCount: number;
  totalRequiredCount: number;
  totalCount: number;
  progressPercentage: number;
  progressDisplay: string;
  attentionBannerMessage?: string | null;
  attentionBannerSubtitle?: string | null;
  hasUnroutedDocuments?: boolean;
  routingWarnings?: string[];
  items: OnboardingCaseItem[];
  timeline: CaseTimelineEvent[];
  activities: CaseActivity[];
  createdAtUtc: string;
  updatedAtUtc?: string | null;
}
