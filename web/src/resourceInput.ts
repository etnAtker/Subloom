import type { Types } from "./store";
export const blank = (): Types["RemoteInput"] => ({
  name: "",
  url: "",
  prefix: "",
  format: "auto",
  zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
  agentId: null,
});

export function suggestName(url: string) {
  try {
    const part = new URL(url).pathname.split("/").pop() ?? "";
    // 不将路径令牌或查询参数作为可共享的名称。
    return /\.(?:ya?ml|list|txt|conf|json)$/i.test(part)
      ? decodeURIComponent(part.replace(/\.[^.]+$/, ""))
      : "";
  } catch {
    return "";
  }
}
