import { Suspense } from "react";
import Workstation from "@/components/Workstation";

export default function WorkstationPage() {
  return (
    <Suspense fallback={<p style={{ padding: "2rem" }} className="muted">Opening case file…</p>}>
      <Workstation />
    </Suspense>
  );
}
