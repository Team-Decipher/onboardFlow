"use client";

import React, { Suspense } from "react";
import { ReturnForCorrectionView } from "@/features/approvals/components/ReturnForCorrectionView";

export default function ReturnForCorrectionPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-[#f3f6f7] flex items-center justify-center p-8 text-xs text-slate-500">
          Loading return-for-correction form...
        </div>
      }
    >
      <ReturnForCorrectionView />
    </Suspense>
  );
}
