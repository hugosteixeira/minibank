import type { ReactNode } from "react";
import { BankHeader } from "./bank-header";

export default function BankLayout({ children }: { children: ReactNode }) {
  return <><BankHeader /><main className="mx-auto grid max-w-4xl gap-6 px-4 py-8 sm:px-8 sm:py-12">{children}</main></>;
}
