import { describe, expect, it } from "vitest";
import { readYaml } from "./yamlDocument";

describe("YAML 编辑器", () => {
  it("整理缩进，保留注释、键顺序、锚点和标量原文", () => {
    const yaml = readYaml(
      "# 出口\nproxy:   &node\n    port:  0012   # 端口\n    ratio:  0.12345678901234567890\n    password: 'true'\ncopy: *node",
    );
    expect(yaml.diagnostics).toEqual([]);
    const formatted = yaml.format();
    expect(formatted).toBe(
      "# 出口\nproxy: &node\n  port: 0012 # 端口\n  ratio: 0.12345678901234567890\n  password: 'true'\ncopy: *node\n",
    );
    expect(readYaml(formatted).format()).toBe(formatted);
  });
  it("保留块文本和仅含注释的文档", () => {
    const block = "text: |-\n  abc\n  xyz\n";
    expect(readYaml(block).format()).toBe(block);
    for (const text of ["", "   ", "# 仅注释"])
      expect(readYaml(text).format()).toBe(text);
  });
  it("标记语法错误，保留无效输入", () => {
    for (const text of [
      "value: *missing",
      "port: 1\nport: 2",
      "items: [",
      "a:\n\tb: true",
      "key: value\n---\nkey: other",
    ]) {
      const yaml = readYaml(text);
      expect(yaml.diagnostics.length).toBeGreaterThan(0);
      for (const { from, to } of yaml.diagnostics) {
        expect(from).toBeGreaterThanOrEqual(0);
        expect(to).toBeGreaterThanOrEqual(from);
        expect(to).toBeLessThanOrEqual(text.length);
      }
      expect(yaml.format()).toBe(text);
    }
  });
});
