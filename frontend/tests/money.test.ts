import assert from "node:assert/strict";
import { test } from "node:test";
import { formatMoney, parseAmount } from "../lib/money.ts";

test("parses Brazilian reais into positive integer cents", () => {
  const amounts = { "12": 1200, "12,3": 1230, "12,34": 1234, "1.234,56": 123456, "0,01": 1, "1.000.000,00": 100000000 };
  for (const [input, expected] of Object.entries(amounts)) assert.equal(parseAmount(input), expected, input);
});

test("rejects invalid amounts", () => {
  for (const input of ["12,345", "-1", "0", "0,00", "abc", "1.000.000,01", "12.34", "1,234.56", " 12", "12\n", "1e2", "12,"]) {
    assert.equal(parseAmount(input), null, input);
  }
});

test("formats cents like the API, including signed and Int64 values", () => {
  assert.equal(formatMoney(123456), "R$ 1.234,56");
  assert.equal(formatMoney(-123456), "-R$ 1.234,56");
  assert.equal(formatMoney(0), "R$ 0,00");
  assert.equal(formatMoney(1), "R$ 0,01");
  assert.equal(formatMoney(-9223372036854775808n), "-R$ 92.233.720.368.547.758,08");
});
