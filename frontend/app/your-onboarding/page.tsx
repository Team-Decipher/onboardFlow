"use client";

import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";

export default function YourOnboardingPage() {
  return (
    <RoleGuard allowedRoles={["Client"]} loginPath="/client/login">
      <WorkspaceLayout>
        <h1 className="text-2xl font-bold text-slate-900">Your Onboarding</h1>
      </WorkspaceLayout>
    </RoleGuard>
  );
}

