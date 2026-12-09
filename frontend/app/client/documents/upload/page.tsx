"use client";

import React, { Suspense } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { RoleGuard } from "@/features/auth/components/RoleGuard";
import { WorkspaceLayout } from "@/features/auth/components/WorkspaceLayout";
import { DocumentUploadPanel } from "@/features/documents/components/DocumentUploadPanel";

function UploadPageContent() {
  const searchParams = useSearchParams();
  const caseId = searchParams.get("caseId") ?? "";
  const itemId = searchParams.get("itemId") ?? "";
  const itemName = searchParams.get("itemName") ?? undefined;
  const isCorrectionUpload = searchParams.get("correction") === "true";

  const rawVersion = searchParams.get("version");
  const version = rawVersion === null ? undefined : Number(rawVersion);
  const returnUrl = caseId ? `/client/documents?caseId=${encodeURIComponent(caseId)}` : "/client/documents";

  if (
    !caseId || !itemId ||
    (isCorrectionUpload && version === undefined) ||
    (version !== undefined && (!Number.isSafeInteger(version) || version < 1))
  ) {
    return (
      <div className="rounded-2xl bg-[#0d272d] border border-[#18434d] p-6 text-slate-200 max-w-xl">
        <p className="text-sm">
          This upload link is invalid. Please select a document from your checklist.
        </p>
        <Link
          href={returnUrl}
          className="inline-block mt-4 text-xs font-semibold text-cyan-400 hover:underline"
        >
          Back to Your documents
        </Link>
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <Link
        href={returnUrl}
        className="inline-block text-xs font-semibold text-cyan-700 hover:underline"
      >
        &larr; Back to Your documents
      </Link>
      <DocumentUploadPanel
        caseId={caseId}
        itemId={itemId}
        itemName={itemName}
        isCorrectionUpload={isCorrectionUpload}
        expectedVersion={isCorrectionUpload ? version : undefined}
      />
    </div>
  );
}

export default function ClientDocumentUploadPage() {
  return (
    <RoleGuard allowedRoles={["Client"]} loginPath="/client/login">
      <WorkspaceLayout breadcrumb="Upload document">
        <div className="max-w-3xl mx-auto">
          <Suspense
            fallback={
              <p className="text-sm text-slate-500">Loading upload form...</p>
            }
          >
            <UploadPageContent />
          </Suspense>
        </div>
      </WorkspaceLayout>
    </RoleGuard>
  );
}
