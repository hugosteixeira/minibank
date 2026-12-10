"use client";

import { useEffect, useState } from "react";
import { bank, errorMessage, type Page } from "@/lib/bank";

export function usePage<T>(route: string) {
  const [page, setPage] = useState(1);
  const [version, setVersion] = useState(0);
  const [result, setResult] = useState<{ page: number; version: number; data?: Page<T>; error?: string }>();

  useEffect(() => {
    const controller = new AbortController();
    const signal = controller.signal;
    void bank<Page<T>>(`${route}?page=${page}&pageSize=20`, { signal }).then(data => {
      if (!signal.aborted) setResult({ page, version, data });
    }).catch(error => {
      if (!signal.aborted) setResult({ page, version, error: errorMessage(error) });
    });
    return () => controller.abort();
  }, [route, page, version]);

  const current = result?.page === page && result.version === version ? result : undefined;
  return { data: current?.data, error: current?.error, setPage, reload: () => setVersion(value => value + 1) };
}
