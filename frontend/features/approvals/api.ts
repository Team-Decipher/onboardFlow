import { RouteDocumentResponse } from "@/features/onboarding/types/onboarding.types";

export async function routeChecklistItemToReviewer(
  caseId: string,
  itemId: string
): Promise<{ ok: boolean; data: RouteDocumentResponse | null }> {
  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";
  const token =
    typeof window !== "undefined" ? localStorage.getItem("onboardflow_token") : null;
  const headers: HeadersInit = token ? { Authorization: `Bearer ${token}` } : {};

  const res = await fetch(
    `${apiUrl}/api/cases/${encodeURIComponent(caseId)}/items/${encodeURIComponent(itemId)}/route`,
    {
      method: "POST",
      headers,
    }
  );

  const data = (await res.json().catch(() => null)) as RouteDocumentResponse | null;
  return { ok: res.ok, data };
}
