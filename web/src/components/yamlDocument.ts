import { parseDocument, visit, type YAMLParseError } from "yaml";
import type { Diagnostic } from "@codemirror/lint";

const messages: Partial<Record<YAMLParseError["code"], string>> = {
  BAD_INDENT: "检查缩进或未闭合的括号",
  BAD_DQ_ESCAPE: "无效的转义字符",
  BAD_SCALAR_START: "值的起始字符无效",
  DUPLICATE_KEY: "键名重复",
  MISSING_CHAR: "缺少分隔符或结束符",
  MULTILINE_IMPLICIT_KEY: "键名不能跨行，请检查冒号和缩进",
  MULTIPLE_DOCS: "请只填写一份 YAML 文档",
  TAB_AS_INDENT: "缩进请使用空格",
  UNEXPECTED_TOKEN: "出现意外字符",
  BLOCK_AS_IMPLICIT_KEY: "请检查冒号和缩进",
};

export function readYaml(text: string) {
  // 仅整理文档结构，避免把前导零和长数字交给 JavaScript 数值转换。
  const doc = parseDocument(text, { schema: "failsafe", prettyErrors: false });
  const diagnostics: Diagnostic[] = doc.errors.map(({ code, pos }) => ({
    from: Math.min(text.length, Math.max(0, pos[0])),
    to: Math.min(text.length, Math.max(0, pos[1])),
    severity: "error",
    message: messages[code] ?? "YAML 语法错误",
  }));
  if (!diagnostics.length && text.includes("*")) {
    const anchors = new Set<string>();
    visit(doc, {
      Value(_, node) {
        if (node.anchor) anchors.add(node.anchor);
      },
      Alias(_, node) {
        if (node.range && !anchors.has(node.source)) {
          const [from, to] = node.range;
          diagnostics.push({
            from,
            to,
            severity: "error",
            message: "找不到对应的锚点",
          });
        }
      },
    });
  }
  return {
    diagnostics,
    format() {
      if (diagnostics.length || !doc.contents) return text;
      return doc.toString({ indent: 2, lineWidth: 0 });
    },
  };
}
