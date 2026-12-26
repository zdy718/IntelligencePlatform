import type { Metadata } from "next";
import Household from "@/household/Household";

export const metadata: Metadata = { title: "Household desk · Bureau of Textile Recovery" };

export default function HouseholdPage() {
  return <Household />;
}
