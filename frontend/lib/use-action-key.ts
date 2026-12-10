"use client";
import { useRef, useState } from "react";
import { actionKey } from "./idempotency";

export function useActionKey() {
  const key = useRef<string | null>(null);
  const locked = useRef(false);
  const [busy, setBusy] = useState(false);

  function rotate(event: "open" | "change" | "success") {
    key.current = actionKey(key.current, event);
  }

  async function submit(action: (key: string) => Promise<void>) {
    if (locked.current) return;
    key.current = actionKey(key.current, "retry");
    locked.current = true;
    setBusy(true);
    try {
      await action(key.current);
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return { busy, rotate, submit };
}
