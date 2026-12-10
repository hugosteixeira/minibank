export function actionKey(current: string | null, event: "open" | "retry" | "change" | "success", create = () => crypto.randomUUID()): string {
  return event === "retry" && current ? current : create();
}
