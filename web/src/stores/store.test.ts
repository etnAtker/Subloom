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

it("局部刷新保留其他来源，移除不再可见的条目", async () => {
  setActivePinia(createPinia());
  const store = useStore();
  const catalog = (ids: string[]) =>
    Response.json({
      sources: ids.map((id) => ({ id, name: id })),
      states: ids.map((id) => ({ id, source: true })),
      rules: [],
    });
  const request = vi
    .fn()
    .mockResolvedValueOnce(catalog(["a", "b"]))
    .mockResolvedValueOnce(catalog(["c"]));
  vi.stubGlobal("fetch", request);
  try {
    await store.loadResources(true);
    await store.loadResources(true, ["a", "c"]);
    expect(request.mock.calls[1][1].body).toBe(JSON.stringify(["a", "c"]));
    expect(store.sources.map((x) => x.id)).toEqual(["b", "c"]);
    expect(store.states.map((x) => x.id)).toEqual(["b", "c"]);
  } finally {
    vi.unstubAllGlobals();
  }
});
