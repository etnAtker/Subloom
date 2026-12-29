import { readFileSync, readdirSync } from "node:fs";
import { parse } from "vue/compiler-sfc";
import { compile } from "@vue/compiler-dom";

// 使用与编辑器相同的原始模板表达式检查分支 key。
for (const path of readdirSync("src", { recursive: true })) {
  if (!path.endsWith(".vue")) continue;
  const filename = "src/" + path;
  const { descriptor, errors } = parse(readFileSync(filename, "utf8"), {
    filename,
  });
  const template = descriptor.template;
  if (template) {
    compile(template.content, {
      expressionPlugins: ["typescript"],
      onError(error) {
        const line = template.loc.start.line + error.loc.start.line - 1;
        console.error(
          `${filename}:${line} vue(${error.code}) ${error.message}`,
        );
        process.exitCode = 1;
      },
    });
  }
  for (const error of errors) {
    console.error(filename, error.message);
    process.exitCode = 1;
  }
}
