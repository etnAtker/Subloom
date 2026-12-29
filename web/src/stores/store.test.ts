import { createPinia, setActivePinia } from "pinia";
import { expect, it, vi } from "vitest";
import { useStore } from "./store";

it("不同操作可以并行，重复提交只执行一次", async () => {
  setActivePinia(createPinia());
  const store = useStore();
  let finish!: () => void;
  const first = store.run(
    () => new Promise<void>((resolve) => (finish = resolve)),
    "",
    "refresh",
  );
  const action = vi.fn(async () => {});
  await store.run(action, "", "refresh");
  expect(action).not.toHaveBeenCalled();
  await store.run(action, "", "save");
  expect(action).toHaveBeenCalledOnce();
  expect(store.busy("refresh")).toBe(true);
  expect(store.busy("save")).toBe(false);
  finish();
  await first;
  expect(store.busy("refresh")).toBe(false);
});
