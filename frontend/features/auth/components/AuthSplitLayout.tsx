import type { ReactNode } from "react";

interface AuthSplitLayoutProps {
  children: ReactNode;
}

export function AuthSplitLayout({ children }: AuthSplitLayoutProps) {
  return (
    <div className="min-h-screen flex font-sans">
      {/* ── Left Branding Panel ── */}
      <div className="hidden lg:flex lg:w-1/2 bg-[#0F292E] flex-col justify-between p-10">
        <div>
          <span className="text-white font-bold text-lg">OnboardFlow</span>
        </div>

        <div>
          <h1 className="text-white text-3xl font-bold leading-snug">
            Great partnerships start here.
          </h1>
          <p className="text-gray-300 text-sm mt-3">
            One place for your clients, documents and every step in between.
          </p>

          <div className="bg-white rounded-2xl p-5 shadow-md mt-8">
            <p className="text-slate-800 font-semibold text-sm mb-4">
              A smoother start
            </p>

            <div className="space-y-3">
              <div className="flex items-center justify-between">
                <span className="text-slate-700 text-sm">Create your case</span>
                <span className="bg-emerald-100 text-emerald-700 text-xs px-2.5 py-0.5 rounded-full font-medium">
                  Approved
                </span>
              </div>
              <div className="flex items-center justify-between">
                <span className="text-slate-700 text-sm">Collect documents</span>
                <span className="bg-emerald-100 text-emerald-700 text-xs px-2.5 py-0.5 rounded-full font-medium">
                  Approved
                </span>
              </div>
              <div className="flex items-center justify-between">
                <span className="text-slate-700 text-sm">Review &amp; approve</span>
                <span className="bg-blue-100 text-blue-700 text-xs px-2.5 py-0.5 rounded-full font-medium">
                  In review
                </span>
              </div>
            </div>

            <div className="mt-5 bg-gray-100 rounded-full h-1.5 overflow-hidden">
              <div className="bg-teal-600 h-1.5 rounded-full w-[65%]" />
            </div>
          </div>
        </div>

        <p className="text-[10px] text-gray-400 uppercase tracking-widest">
          CLIENT ONBOARDING &amp; DOCUMENT WORKFLOW
        </p>
      </div>

      {/* ── Right Form Panel ── */}
      <div className="w-full lg:w-1/2 bg-white flex items-center justify-center">
        <div className="w-full max-w-md px-10 py-12 mx-auto">{children}</div>
      </div>
    </div>
  );
}
