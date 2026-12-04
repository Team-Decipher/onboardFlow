import { RouteDocumentResponse } from "@/features/onboarding/types/onboarding.types";
import {
  ApproveStepResponse,
  RejectDocumentResponse,
  ReturnForCorrectionResponse,
  ReviewerQueueResponse,
  ReviewTaskDetail,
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
    }
  );

  const payload = await res.json().catch(() => null);
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReviewerQueueResponse) : null,
    message: !res.ok && payload && typeof payload.message === "string" ? payload.message : undefined,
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
    }
  );

  const payload = await res.json().catch(() => null);
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReviewTaskDetail) : null,
    message: !res.ok && payload && typeof payload.message === "string" ? payload.message : undefined,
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
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as RejectDocumentResponse) : null,
    message: !res.ok && payload && typeof payload.message === "string" ? payload.message : undefined,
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
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ReturnForCorrectionResponse) : null,
    message:
      !res.ok && payload && typeof payload.message === "string"
        ? payload.message
        : undefined,
  };
}

export async function approveApprovalStep(
  stepId: string,
  comment?: string
): Promise<ApiResult<ApproveStepResponse>> {
  const res = await fetch(
    `${getApiUrl()}/api/approval-steps/${encodeURIComponent(stepId)}/approve`,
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
  return {
    ok: res.ok,
    status: res.status,
    data: res.ok ? (payload as ApproveStepResponse) : null,
    message: !res.ok && payload && typeof payload.message === "string" ? payload.message : undefined,
  };
}
