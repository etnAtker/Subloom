export function createApi(
  getCsrf: () => string,
  onUnauthorized: () => Promise<void>,
) {
  return async function api(
    path: string,
    data?: unknown,
    method = data === undefined ? "GET" : "POST",
    onSuccess?: (headers: Headers) => void,
    signal?: AbortSignal,
  ) {
    const res = await fetch("/api/" + path, {
      method,
      signal,
      headers: {
        "Content-Type": "application/json",
        "X-CSRF": getCsrf(),
      },
      body: JSON.stringify(data),
    });
    const text = await res.text();
    const json = res.headers.get("Content-Type")?.includes("application/json");
    if (!res.ok) {
      if (res.status === 401) await onUnauthorized();
      throw Error(
        res.status === 409
          ? "名称已占用或版本已变化，请刷新后重试"
          : res.status === 401
            ? "会话已过期或账号密码无效"
            : res.status === 403
              ? "没有操作权限"
              : res.status === 400 && json
                ? (JSON.parse(text)?.message ?? JSON.parse(text))
                : "请求失败（" + res.status + "）",
      );
    }
    onSuccess?.(res.headers);
    return json ? JSON.parse(text) : text;
  };
}
