import type { Types } from "./store";
export type Mirror = Types["MirrorInput"] & { id: string; count?: number };
type Prefixes = Pick<Mirror, "original" | "replacement">;

function publicAddress(value: string) {
  try {
    const url = new URL(value);
    if (url.protocol !== "https:" || url.username || url.password) return;
    for (const key of url.searchParams.keys()) {
      if (
        /^(token|access_token|auth|authorization|key|api_key|apikey|password|signature|sig|x-amz-signature)$/i.test(
          key,
        )
      )
        return;
    }
    return url;
  } catch {
    return;
  }
}

export function rewrite(url: string, mirror: Prefixes) {
  if (
    !mirror.original ||
    !mirror.replacement ||
    !url.startsWith(mirror.original)
  )
    return;
  const from = publicAddress(url),
    to = publicAddress(mirror.replacement);
  if (
    !from ||
    !to ||
    (mirror.original !== "https://" &&
      publicAddress(mirror.original)?.origin !== from.origin)
  )
    return;
  const target = mirror.replacement + url.slice(mirror.original.length);
  return publicAddress(target)?.origin === to.origin ? target : undefined;
}

export function matchMirror(
  mirrors: Mirror[],
  id: string | null | undefined,
  url: string,
) {
  return mirrors.find((m) => m.id === id && rewrite(url, m));
}
export const mirrorWarning =
  "镜像可见请求路径和查询参数。请勿使用含凭据的地址。认证头和私有请求头不会转发。";
