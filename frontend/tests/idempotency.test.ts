import assert from "node:assert/strict";
import { test } from "node:test";
import { actionKey } from "../lib/idempotency.ts";

test("keeps one key across retries and replaces it on change, success and a new action", () => {
  let count = 0;
  const create = () => `key-${++count}`;
  const first = actionKey(null, "open", create);
  assert.equal(actionKey(first, "retry", create), first);
  assert.equal(actionKey(first, "retry", create), first);
  const changed = actionKey(first, "change", create);
  assert.notEqual(changed, first);
  assert.equal(actionKey(changed, "retry", create), changed);
  const succeeded = actionKey(changed, "success", create);
  assert.notEqual(succeeded, changed);
  assert.notEqual(actionKey(succeeded, "open", create), succeeded);
});
