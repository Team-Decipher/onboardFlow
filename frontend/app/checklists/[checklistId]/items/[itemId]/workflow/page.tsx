"use client";

import React, { Suspense } from "react";
import { useParams } from "next/navigation";
import { ApprovalWorkflowEditor } from "@/features/approvals/components/ApprovalWorkflowEditor";

function ChecklistItemWorkflowContent() {
  const params = useParams<{ checklistId: string; itemId: string }>();
  const checklistId = typeof params?.checklistId === "string" ? params.checklistId : undefined;
  const itemId = typeof params?.itemId === "string" ? params.itemId : undefined;

  return (
    <ApprovalWorkflowEditor
      key={`${checklistId ?? ""}-${itemId ?? ""}`}
      initialChecklistId={checklistId}
      initialItemId={itemId}
    />
  );
}

export default function ChecklistItemWorkflowPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f3f6f7] flex items-center justify-center p-8 text-xs text-slate-500 font-medium">
          Loading approval workflow...
        </div>
      }
    >
      <ChecklistItemWorkflowContent />
    </Suspense>
  );
}
