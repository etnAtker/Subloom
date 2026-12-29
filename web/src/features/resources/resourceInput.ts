import type { Agent, Types } from "../../api/models";
export const ruleFormats = [
  { label: "自动识别", value: "auto" },
  ...["classical", "domain", "ipcidr"].map((value) => ({
    label: value,
    value,
  })),
];

export function outletOptions(list: Agent[], id?: string | null) {
  const agents = list.map((a) => ({
    value: a.id,
    label:
      a.name + " · " + (!a.enabled ? "已禁用" : a.online ? "在线" : "离线"),
    disabled: !a.enabled,
  }));
  if (id && !agents.some((a) => a.value === id))
    agents.push({ value: id, label: "原出口已禁用", disabled: true });
  return [{ label: "Server", value: "" }, ...agents];
}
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
