// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import UnauthorizedPage from "./page";

const { router } = vi.hoisted(() => ({ router: { push: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
}));

vi.mock("next/link", () => ({
  default: ({ href, children }: { href: string; children: ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

function makeToken(expiration: number) {
  const payload = btoa(JSON.stringify({ exp: expiration }))
    .replace(/=/g, "")
    .replace(/\+/g, "-")
    .replace(/\//g, "_");
  return `header.${payload}.signature`;
}

function storeSession(role: string, token = makeToken(Date.now() / 1000 + 3600)) {
  localStorage.setItem("onboardflow_token", token);
  localStorage.setItem(
    "onboardflow_user",
    JSON.stringify({
      id: `${role.toLowerCase()}-id`,
      email: `${role.toLowerCase()}@example.com`,
      fullName: `${role} User`,
      role,
    })
  );
  document.cookie = `onboardflow_token=${token}; path=/; max-age=28800`;
  document.cookie = `onboardflow_role=${role}; path=/; max-age=28800`;
}

describe("UnauthorizedPage role-aware navigation", () => {
  beforeEach(() => {
    localStorage.clear();
    document.cookie = "onboardflow_token=; path=/; max-age=0";
    document.cookie = "onboardflow_role=; path=/; max-age=0";
    router.push.mockReset();
  });

  afterEach(() => cleanup());

  it("returns Clients to their portal and signs them out to client login", () => {
    storeSession("Client");
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Return to your workspace" })).toHaveAttribute(
      "href",
      "/your-onboarding"
    );
    fireEvent.click(screen.getByRole("button", { name: "Sign in with another account" }));

    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
    expect(document.cookie).not.toContain("onboardflow_token=");
    expect(document.cookie).not.toContain("onboardflow_role=Client");
    expect(router.push).toHaveBeenCalledWith("/client/login");
  });

  it("returns staff to the dashboard and signs them out to staff login", () => {
    storeSession("Reviewer");
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Return to your workspace" })).toHaveAttribute(
      "href",
      "/dashboard"
    );
    fireEvent.click(screen.getByRole("button", { name: "Sign in with another account" }));

    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
    expect(router.push).toHaveBeenCalledWith("/login");
  });

  it("sends expired client sessions to client login rather than a workspace", () => {
    storeSession("Client", makeToken(Date.now() / 1000 - 60));
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Sign in to your workspace" })).toHaveAttribute(
      "href",
      "/client/login"
    );
  });

  it("sends malformed client tokens to client login rather than a workspace", () => {
    storeSession("Client", "not-a-jwt");
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Sign in to your workspace" })).toHaveAttribute(
      "href",
      "/client/login"
    );
  });

  it("sends a Client profile without a token to client login", () => {
    localStorage.setItem(
      "onboardflow_user",
      JSON.stringify({
        id: "client-id",
        email: "client@example.com",
        fullName: "Client User",
        role: "Client",
      })
    );
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Sign in to your workspace" })).toHaveAttribute(
      "href",
      "/client/login"
    );
  });

  it("handles absent session state by offering staff sign-in", () => {
    render(<UnauthorizedPage />);

    expect(screen.getByRole("link", { name: "Sign in to your workspace" })).toHaveAttribute(
      "href",
      "/login"
    );
    fireEvent.click(screen.getByRole("button", { name: "Sign in with another account" }));
    expect(router.push).toHaveBeenCalledWith("/login");
  });
});
