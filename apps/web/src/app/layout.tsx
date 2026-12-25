import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "Sock Intelligence Platform · Bureau of Textile Recovery",
  description: "An intelligence workstation for reconstructing the disappearance of a single sock.",
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
