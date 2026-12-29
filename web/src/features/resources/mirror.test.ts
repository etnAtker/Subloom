import { describe, expect, it } from "vitest";
import { rewrite } from "./mirror";
const original = "https://rules.example.org/";
const replacement = "https://cdn.example.org/";
const suffix = "repo/main/abc%20d.list?ref=main";
describe("镜像前缀", () => {
  it("只替换开头，保留编码、路径和普通查询", () => {
    expect(rewrite(original + suffix, { original, replacement })).toBe(
      replacement + suffix,
    );
    expect(
      rewrite(original + suffix, {
        original,
        replacement: replacement + original,
      }),
    ).toBe(replacement + original + suffix);
  });
  it("协议前缀可以跨站点复用", () => {
    const m = { original: "https://", replacement: replacement + "https://" };
    expect(rewrite(original + suffix, m)).toBe(replacement + original + suffix);
    expect(rewrite("https://another.example/a", m)).toBe(
      replacement + "https://another.example/a",
    );
    expect(rewrite("https://a:b@rules.example.org/", m)).toBeUndefined();
  });
  it("拒绝凭据、跨主机误匹配和无效目标", () => {
    expect(
      rewrite(original + "?access_token=x", { original, replacement }),
    ).toBeUndefined();
    expect(
      rewrite("https://a:b@rules.example.org/", {
        original: "https://a:b@rules.example.org/",
        replacement,
      }),
    ).toBeUndefined();
    expect(
      rewrite("https://rules.example.org.other.example/a", {
        original: "https://rules.example.org",
        replacement,
      }),
    ).toBeUndefined();
    expect(
      rewrite(original + suffix, {
        original,
        replacement: "http://cdn.example.org/",
      }),
    ).toBeUndefined();
  });
});
