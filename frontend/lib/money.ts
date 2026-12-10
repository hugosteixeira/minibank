export function parseAmount(input: string): number | null {
  if (!/^(?:[0-9]+|[1-9][0-9]{0,2}(?:\.[0-9]{3})+)(?:,[0-9]{1,2})?$/.test(input) || /\s/.test(input)) return null;
  const [whole, fraction = ""] = input.split(",");
  const cents = BigInt(whole.replaceAll(".", "") + fraction.padEnd(2, "0"));
  return cents > 0n && cents <= 100_000_000n ? Number(cents) : null;
}

export function formatMoney(cents: number | bigint): string {
  const value = BigInt(cents);
  const digits = (value < 0n ? -value : value).toString().padStart(3, "0");
  const whole = digits.slice(0, -2).replace(/\B(?=(\d{3})+(?!\d))/g, ".");
  return `${value < 0n ? "-" : ""}R$ ${whole},${digits.slice(-2)}`;
}
