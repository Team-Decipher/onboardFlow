import { RouteDocumentResponse } from "@/features/onboarding/types/onboarding.types";
import {
  ApproveStepResponse,
  ChecklistItemApprovalStepInput,
  ChecklistItemApprovalWorkflow,
  ChecklistTemplateItemSummary,
  ChecklistTemplateSummary,
  RejectApprovalStepResponse,
  RejectDocumentResponse,
  ReturnForCorrectionResponse,
  ReviewerQueueResponse,
  ReviewTaskDetail,
  SetStepDueDateResponse,
} from "./types";

const getApiUrl = () => process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

function buildAuthHeaders(): HeadersInit {
  const token =
    typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
  return token ? { Authorization: `Bearer ${token}` } : {};
}

export interface ApiResult<T> {
  ok: boolean;
  status: number;
  data: T | null;
  message?: string;
  errors?: Record<string, string[]> | string[];
}

function extractErrorMessage(payload: unknown): {
  message?: string;
  errors?: Record<string, string[]> | string[];
} {
  if (!payload || typeof payload !== "object") {
    return {};
  }

  const record = payload as Record<string, unknown>;
  const message =
    typeof record.message === "string"
      ? record.message
      : typeof record.detail === "string"
      ? record.detail
      : typeof record.title === "string"
      ? record.title
      : undefined;

  let errors: Record<string, string[]> | string[] | undefined;
  if (Array.isArray(record.errors)) {
    errors = record.errors.filter((e): e is string => typeof e === "string");
  } else if (record.errors && typeof record.errors === "object") {
    errors = record.errors as Record<string, string[]>;
  }

  return { message, errors };
}

export async function routeChecklistItemToReviewer(
  caseId: string,
  itemId: string
): Promise<{ ok: boolean; data: RouteDocumentResponse | null }> {
  const res = await fetch(
    `${getApiUrl()}/api/cases/${encodeURIComponent(caseId)}/items/${encodeURIComponent(itemId)}/route`,
    {
      method: "POST",
      headers: buildAuthHeaders(),
    }
  );

  const data = (await res.json().catch(() => null)) as RouteDocumentResponse | null;
  return { ok: res.ok, data };
}

export async function getMyReviewQueue(params?: {
  search?: string;
  dueDate?: string;
  overdueOnly?: boolean;
}): Promise<ApiResult<ReviewerQueueResponse>> {
  const query = new URLSearchParams();
  if (params?.search?.trim()) {
    query.set("search", params.search.trim());
  }
  if (params?.dueDate && params.dueDate !== "all") {
    query.set("dueDate", params.dueDate);
  }
  if (params?.overdueOnly) {
    query.set("overdueOnly", "true");
  }

  const qs = query.toString();
  const res = await fetch(
    `${getApiUrl()}/api/approvals/my-queue${qs ? `?${qs}` : ""}`,
    {
      method: "GET",
      headers: buildAuthHeaders(),
      cache: "no-store",
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReviewerQueueResponse) : null,
    message,
    errors,
  };
}

export async function getReviewTaskDetail(
  approvalStepId: string
): Promise<ApiResult<ReviewTaskDetail>> {
  const res = await fetch(
    `${getApiUrl()}/api/approvals/my-queue/${encodeURIComponent(approvalStepId)}`,
    {
      method: "GET",
      headers: buildAuthHeaders(),
      cache: "no-store",
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReviewTaskDetail) : null,
    message,
    errors,
  };
}

export async function rejectReviewTask(
  targetId: string,
  rejectionComment: string,
  approvalStepId?: string
): Promise<ApiResult<RejectDocumentResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/reviews/${encodeURIComponent(targetId)}/reject`,
    {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      body: JSON.stringify({
        rejectionComment,
        ...(approvalStepId ? { approvalStepId } : {}),
      }),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as RejectDocumentResponse) : null,
    message,
    errors,
  };
}

export async function returnReviewTaskForCorrection(
  targetId: string,
  reason: string,
  approvalStepId?: string
): Promise<ApiResult<ReturnForCorrectionResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/reviews/${encodeURIComponent(targetId)}/return-for-correction`,
    {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      body: JSON.stringify({
        reason,
        ...(approvalStepId ? { approvalStepId } : {}),
      }),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReturnForCorrectionResponse) : null,
    message,
    errors,
  };
}

export async function approveApprovalStep(
  stepId: string,
  comment?: string
): Promise<ApiResult<ApproveStepResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/approvals/${encodeURIComponent(stepId)}/approve`,
    {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      body: JSON.stringify({
        comment: comment?.trim() || null,
      }),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ApproveStepResponse) : null,
    message,
    errors,
  };
}

export async function rejectApprovalStep(
  approvalStepId: string,
  reason: string,
  comment?: string
): Promise<ApiResult<RejectApprovalStepResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/approvals/${encodeURIComponent(approvalStepId)}/reject`,
    {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      body: JSON.stringify({
        reason: reason.trim(),
        comment: comment?.trim() || null,
      }),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as RejectApprovalStepResponse) : null,
    message,
    errors,
  };
}

export async function getChecklistTemplates(): Promise<ApiResult<ChecklistTemplateSummary[]>> {
  const res = await fetch(`${getApiUrl()}/api/checklist-templates`, {
    method: "GET",
    headers: buildAuthHeaders(),
  });

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ChecklistTemplateSummary[]) : null,
    message,
    errors,
  };
}

export async function getChecklistTemplateItems(
  checklistId: string
): Promise<ApiResult<ChecklistTemplateItemSummary[]>> {
  const res = await fetch(
    `${getApiUrl()}/api/checklist-templates/${encodeURIComponent(checklistId)}/items`,
    {
      method: "GET",
      headers: buildAuthHeaders(),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ChecklistTemplateItemSummary[]) : null,
    message,
    errors,
  };
}

export async function getChecklistItemApprovalWorkflow(
  checklistId: string,
  itemId: string
): Promise<ApiResult<ChecklistItemApprovalWorkflow>> {
  const res = await fetch(
    `${getApiUrl()}/api/checklists/${encodeURIComponent(checklistId)}/items/${encodeURIComponent(itemId)}/approval-steps`,
    {
      method: "GET",
      headers: buildAuthHeaders(),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ChecklistItemApprovalWorkflow) : null,
    message,
    errors,
  };
}

export async function updateChecklistItemApprovalWorkflow(
  checklistId: string,
  itemId: string,
  steps: ChecklistItemApprovalStepInput[]
): Promise<ApiResult<ChecklistItemApprovalWorkflow>> {
  const res = await fetch(
    `${getApiUrl()}/api/checklists/${encodeURIComponent(checklistId)}/items/${encodeURIComponent(itemId)}/approval-steps`,
    {
      method: "PUT",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      body: JSON.stringify({ steps }),
    }
  );

  const payload = await res.json().catch(() => null);
  const { message, errors } = !res.ok ? extractErrorMessage(payload) : {};
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ChecklistItemApprovalWorkflow) : null,
    message,
    errors,
  };
}

export async function setApprovalStepDueDate(
  stepId: string,
  dueDate: string
): Promise<ApiResult<SetStepDueDateResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/approval-steps/${encodeURIComponent(stepId)}/due-date`,
    {
      method: "PUT",
      headers: {
        "Content-Type": "application/json",
        ...buildAuthHeaders(),
      },
      cache: "no-store",
      body: JSON.stringify({ dueDate }),
    }
  );

  const payload = await res.json().catch(() => null);
  const parsed = !res.ok ? extractErrorMessage(payload) : {};
  let message = parsed.message;

  if (!res.ok && !message) {
    if (res.status === 401) {
      message = "Your session has expired. Please sign in again.";
    } else if (res.status === 403) {
      message = "You do not have permission to change approval due dates.";
    } else if (res.status === 404) {
      message = "The selected approval step was not found.";
    } else if (res.status === 409) {
      message = "This approval step cannot be updated because it is no longer pending or was modified concurrently.";
    } else if (res.status === 400) {
      message = "Please choose a valid future due date.";
    } else {
      message = `Unable to update due date (${res.status}).`;
    }
  }

  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as SetStepDueDateResponse) : null,
    message,
    errors: parsed.errors,
  };
}
