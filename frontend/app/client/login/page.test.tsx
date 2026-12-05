// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import ClientLoginPage from "./page";

const { router } = vi.hoisted(() => ({ router: { push: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
}));

vi.mock("next/link", () => ({
  default: ({
    href,
    children,
  }: {
    href: string;
    children: ReactNode;
  }) => <a href={href}>{children}</a>,
}));

const clientUser = {
  id: "client-user-id",
  email: "client@example.com",
  fullName: "Client User",
  role: "Client",
  clientOrganisationId: "client-organisation-id",
  isActive: true,
};

function responseFor(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

function fillLoginForm() {
  fireEvent.change(screen.getByLabelText("Email address"), {
    target: { value: "client@example.com" },
  });
  fireEvent.change(screen.getByLabelText("Password"), {
    target: { value: "correct-password" },
  });
}

describe("ClientLoginPage", () => {
  beforeEach(() => {
    localStorage.clear();
    document.cookie = "onboardflow_token=; path=/; max-age=0";
    document.cookie = "onboardflow_role=; path=/; max-age=0";
    router.push.mockReset();
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("renders a client-only sign-in form", () => {
    render(<ClientLoginPage />);

    expect(screen.getByText("Client Portal")).toBeInTheDocument();
    expect(screen.getByLabelText("Email address")).toBeInTheDocument();
    expect(screen.getByLabelText("Password")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Administrator" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Staff sign in" })).toHaveAttribute("href", "/login");
  });

  it("submits Client role, stores the shared credentials, and redirects to the portal", async () => {
    vi.mocked(fetch).mockResolvedValue(
      responseFor({ token: "client.jwt.token", user: clientUser })
    );
    render(<ClientLoginPage />);
    fillLoginForm();

    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/your-onboarding"));
    expect(vi.mocked(fetch)).toHaveBeenCalledWith(
      "http://localhost:5000/api/auth/login",
      expect.objectContaining({
        method: "POST",
        body: JSON.stringify({
          email: "client@example.com",
          password: "correct-password",
          role: "Client",
        }),
      })
    );
    expect(localStorage.getItem("onboardflow_token")).toBe("client.jwt.token");
    expect(JSON.parse(localStorage.getItem("onboardflow_user") ?? "null")).toEqual(clientUser);
    expect(document.cookie).toContain("onboardflow_token=client.jwt.token");
    expect(document.cookie).toContain("onboardflow_role=Client");
  });

  it("shows a generic message and stores nothing for invalid credentials", async () => {
    vi.mocked(fetch).mockResolvedValue(responseFor({ message: "Invalid login" }, 401));
    render(<ClientLoginPage />);
    fillLoginForm();

    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Unable to sign in");
    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
    expect(router.push).not.toHaveBeenCalled();
  });

  it("handles server errors without storing credentials", async () => {
    vi.mocked(fetch).mockResolvedValue(responseFor({ message: "Internal error" }, 500));
    render(<ClientLoginPage />);
    fillLoginForm();

    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Unable to sign in");
    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
  });

  it("handles network errors without storing credentials", async () => {
    vi.mocked(fetch).mockRejectedValue(new Error("network unavailable"));
    render(<ClientLoginPage />);
    fillLoginForm();

    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Unable to sign in");
    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
    expect(router.push).not.toHaveBeenCalled();
  });

  it("rejects a successful response for a non-Client user", async () => {
    vi.mocked(fetch).mockResolvedValue(
      responseFor({
        token: "staff.jwt.token",
        user: { ...clientUser, role: "Administrator", clientOrganisationId: null },
      })
    );
    render(<ClientLoginPage />);
    fillLoginForm();

    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Unable to sign in");
    expect(localStorage.getItem("onboardflow_token")).toBeNull();
    expect(localStorage.getItem("onboardflow_user")).toBeNull();
    expect(router.push).not.toHaveBeenCalled();
  });

  it("prevents duplicate submissions while the request is pending", async () => {
    let resolveResponse!: (response: Response) => void;
    vi.mocked(fetch).mockReturnValue(
      new Promise((resolve) => {
        resolveResponse = resolve;
      })
    );
    render(<ClientLoginPage />);
    fillLoginForm();

    const form = screen.getByRole("button", { name: "Sign in" }).closest("form");
    if (!form) throw new Error("Client login form was not rendered.");
    fireEvent.submit(form);
    fireEvent.submit(form);

    expect(vi.mocked(fetch)).toHaveBeenCalledTimes(1);
    resolveResponse(responseFor({ token: "client.jwt.token", user: clientUser }));
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/your-onboarding"));
  });
});
