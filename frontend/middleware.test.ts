import { NextRequest } from "next/server";
import { describe, expect, it } from "vitest";
import { middleware } from "./middleware";

function makeRequest(path: string, role?: string, token?: string) {
  const headers = new Headers();
  if (role) headers.set("cookie", `onboardflow_role=${role}`);
  if (token) {
    const cookies = [
      role ? `onboardflow_role=${role}` : null,
      `onboardflow_token=${token}`,
    ].filter(Boolean);
    headers.set("cookie", cookies.join("; "));
  }
  return new NextRequest(new URL(path, "http://localhost"), { headers });
}

function redirectPath(response: Response) {
  const location = response.headers.get("location");
  if (!location) throw new Error("Expected middleware to redirect.");
  return new URL(location).pathname;
}

describe("client and staff route middleware", () => {
  it("allows anonymous visitors to open the client login page", () => {
    const response = middleware(makeRequest("/client/login"));

    expect(response.headers.get("x-middleware-next")).toBe("1");
  });

  it("redirects anonymous visitors from client pages to client login", () => {
    expect(redirectPath(middleware(makeRequest("/client/documents")))).toBe("/client/login");
    expect(redirectPath(middleware(makeRequest("/your-onboarding")))).toBe("/client/login");
  });

  it("allows Client sessions on client pages and redirects them from client login", () => {
    const request = makeRequest("/your-onboarding", "Client", "test-token");
    expect(middleware(request).headers.get("x-middleware-next")).toBe("1");

    const loginRequest = makeRequest("/client/login", "Client", "test-token");
    expect(redirectPath(middleware(loginRequest))).toBe("/your-onboarding");
  });

  it("redirects authenticated staff away from client login", () => {
    for (const role of ["Administrator", "OnboardingManager", "Reviewer"]) {
      expect(
        redirectPath(middleware(makeRequest("/client/login", role, "staff-token")))
      ).toBe("/dashboard");
    }
  });

  it("allows client login for missing tokens or unrecognized roles", () => {
    expect(middleware(makeRequest("/client/login")).headers.get("x-middleware-next")).toBe("1");
    expect(
      middleware(makeRequest("/client/login", "UnknownRole", "unknown-role-token")).headers.get(
        "x-middleware-next"
      )
    ).toBe("1");
  });

  it("redirects Client users from staff login to the client portal", () => {
    expect(
      redirectPath(middleware(makeRequest("/login", "Client", "client-token")))
    ).toBe("/your-onboarding");
  });

  it("redirects authenticated staff from staff login to the dashboard", () => {
    expect(
      redirectPath(middleware(makeRequest("/login", "Reviewer", "staff-token")))
    ).toBe("/dashboard");
  });

  it("blocks staff roles from client-only pages", () => {
    for (const role of ["Administrator", "Reviewer", "OnboardingManager"]) {
      const request = makeRequest("/your-onboarding", role, "test-token");
      expect(redirectPath(middleware(request))).toBe("/unauthorized");
    }
  });

  it("blocks Client sessions from staff-only routes while allowing the shared case detail route", () => {
    for (const path of ["/dashboard", "/overview", "/review-queue", "/admin/users", "/cases"]) {
      const request = makeRequest(path, "Client", "test-token");
      expect(redirectPath(middleware(request))).toBe("/unauthorized");
    }

    const sharedCaseDetail = makeRequest(
      "/manager/cases/case-id",
      "Client",
      "test-token"
    );
    expect(middleware(sharedCaseDetail).headers.get("x-middleware-next")).toBe("1");
    expect(
      redirectPath(middleware(makeRequest("/manager/cases/create", "Client", "test-token")))
    ).toBe("/unauthorized");
    expect(redirectPath(middleware(makeRequest("/manager/cases/case-id")))).toBe("/login");
  });

  it("preserves staff route and Administrator restrictions", () => {
    expect(redirectPath(middleware(makeRequest("/dashboard")))).toBe("/login");
    expect(redirectPath(middleware(makeRequest("/admin/users", "Reviewer", "test-token")))).toBe(
      "/unauthorized"
    );
    expect(
      middleware(makeRequest("/admin/users", "Administrator", "test-token")).headers.get(
        "x-middleware-next"
      )
    ).toBe("1");
  });

  it("restricts approval workflow routes to Administrators only", () => {
    const workflowRoutes = [
      "/approval-workflows",
      "/checklists/11111111-1111-1111-1111-111111111111/items/22222222-2222-2222-2222-222222222222/workflow",
    ];

    for (const path of workflowRoutes) {
      expect(redirectPath(middleware(makeRequest(path)))).toBe("/login");

      for (const role of ["Client", "Reviewer", "OnboardingManager"]) {
        expect(redirectPath(middleware(makeRequest(path, role, "test-token")))).toBe(
          "/unauthorized"
        );
      }

      expect(
        middleware(makeRequest(path, "Administrator", "admin-token")).headers.get(
          "x-middleware-next"
        )
      ).toBe("1");
    }
  });
});
