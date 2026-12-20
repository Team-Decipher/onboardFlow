// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SetStepDueDateControl } from "./SetStepDueDateControl";

const mockUseAuth = vi.fn();
vi.mock("@/features/auth/hooks/useAuth", () => ({
  useAuth: () => mockUseAuth(),
}));

const request = vi.fn<typeof fetch>();

function formatLocalYmd(date: Date): string {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, "0");
  const day = String(date.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

function getRelativeLocalYmd(offsetDays: number): string {
  const d = new Date();
  d.setDate(d.getDate() + offsetDays);
  return formatLocalYmd(d);
}

beforeEach(() => {
  vi.stubGlobal("fetch", request);
  localStorage.setItem("onboardflow_token", "test-token");
  mockUseAuth.mockReturnValue({
    user: { id: "mgr-1", role: "OnboardingManager", fullName: "Maya Chen" },
  });
});

afterEach(() => {
  cleanup();
  request.mockReset();
  mockUseAuth.mockReset();
  localStorage.clear();
  vi.unstubAllGlobals();
});

describe("SetStepDueDateControl", () => {
  it.each(["Reviewer", "Client"])("is hidden for %s role", (role) => {
    mockUseAuth.mockReturnValue({ user: { id: "u-1", role } });
    const { container } = render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Pending"
        checklistItemStatus="In review"
        currentDueDate={getRelativeLocalYmd(5)}
      />
    );
    expect(container).toBeEmptyDOMElement();
  });

  it("is hidden when the step or checklist item is not pending", () => {
    const first = render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Approved"
        checklistItemStatus="In review"
        currentDueDate={getRelativeLocalYmd(5)}
      />
    );
    expect(first.container).toBeEmptyDOMElement();
    first.unmount();

    const second = render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Pending"
        checklistItemStatus="Approved"
        currentDueDate={getRelativeLocalYmd(5)}
      />
    );
    expect(second.container).toBeEmptyDOMElement();
  });

  it("sets min to today and disables Save for empty, unchanged, or past dates", () => {
    const todayYmd = getRelativeLocalYmd(0);
    const yesterdayYmd = getRelativeLocalYmd(-1);
    const currentYmd = getRelativeLocalYmd(5);
    const nextYmd = getRelativeLocalYmd(8);

    render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Pending"
        currentDueDate={`${currentYmd}T00:00:00Z`}
      />
    );

    fireEvent.click(screen.getByRole("button", { name: "Change due date" }));

    const input = screen.getByLabelText("Due date");
    const saveButton = screen.getByRole("button", { name: "Save" });

    expect(input).toHaveAttribute("min", todayYmd);
    expect(saveButton).toBeDisabled(); // unchanged

    fireEvent.change(input, { target: { value: "" } });
    expect(saveButton).toBeDisabled(); // empty

    fireEvent.change(input, { target: { value: yesterdayYmd } });
    expect(saveButton).toBeDisabled(); // past

    fireEvent.change(input, { target: { value: nextYmd } });
    expect(saveButton).toBeEnabled();
  });

  it("submits the updated date, calls onUpdated, and displays the success message", async () => {
    const currentYmd = getRelativeLocalYmd(3);
    const newYmd = getRelativeLocalYmd(10);
    const onUpdated = vi.fn();

    request.mockResolvedValueOnce(
      Response.json(
        {
          approvalStepId: "step-1",
          onboardingCaseId: "case-1",
          caseChecklistItemId: "item-1",
          previousDueDate: `${currentYmd}T00:00:00Z`,
          dueDate: "2099-05-15T00:00:00Z",
          updatedAtUtc: "2026-12-20T10:30:00Z",
        },
        { status: 200 }
      )
    );

    render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Pending"
        currentDueDate={`${currentYmd}T00:00:00Z`}
        onUpdated={onUpdated}
      />
    );

    fireEvent.click(screen.getByRole("button", { name: "Change due date" }));
    fireEvent.change(screen.getByLabelText("Due date"), { target: { value: newYmd } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));

    await waitFor(() => expect(onUpdated).toHaveBeenCalledTimes(1));

    expect(request).toHaveBeenCalledWith(
      expect.stringContaining("/api/approval-steps/step-1/due-date"),
      expect.objectContaining({
        method: "PUT",
        cache: "no-store",
        headers: expect.objectContaining({
          Authorization: "Bearer test-token",
          "Content-Type": "application/json",
        }),
        body: JSON.stringify({ dueDate: newYmd }),
      })
    );

    expect(screen.getByRole("status")).toHaveTextContent("Due date updated to 15 May 2099.");
  });

  it.each([
    [400, "The due date cannot be in the past."],
    [403, "You do not have permission to change due dates."],
    [404, "Approval step was not found."],
    [409, "Only Pending approval steps can have their due date changed."],
  ] as const)("displays the %i API error inline", async (status, apiMessage) => {
    const newYmd = getRelativeLocalYmd(7);
    const onUpdated = vi.fn();

    request.mockResolvedValueOnce(Response.json({ message: apiMessage }, { status }));

    render(
      <SetStepDueDateControl
        stepId="step-1"
        stepStatus="Pending"
        currentDueDate={null}
        onUpdated={onUpdated}
      />
    );

    fireEvent.click(screen.getByRole("button", { name: "Change due date" }));
    fireEvent.change(screen.getByLabelText("Due date"), { target: { value: newYmd } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(apiMessage);
    expect(onUpdated).not.toHaveBeenCalled();
  });
});
