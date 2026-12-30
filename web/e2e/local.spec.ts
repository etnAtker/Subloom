import { test, expect, type Page } from "@playwright/test";
import { randomUUID } from "node:crypto";
function actions(page: Page) {
  return (name: string) =>
    page
      .getByRole(
        ["节点集合", "分流规则", "基础设置", "代理组", "分发与历史"].includes(
          name,
        )
          ? "tab"
          : "button",
        { name, exact: true },
      )
      .click({ timeout: 5000 });
}
async function more(page: Page, label: string) {
  await actions(page)("更多操作");
  await page
    .locator(".n-dropdown-menu")
    .getByText(label, { exact: true })
    .click();
}
test.beforeEach(async ({ page }) => {
  await page.goto("/");
  await page.getByLabel("用户名").fill("alice");
  await page.getByLabel("密码").fill("local-test-only");
  await page.getByRole("button", { name: /^(创建并登录|登录)$/ }).click();
  await expect(
    page.getByRole("heading", { name: "配置", exact: true }),
  ).toBeVisible();
});
test("本地节点、规则、发布与吊销", async ({ page, request }) => {
  page.on("pageerror", (err) => console.error(err.message));
  const click = actions(page);

  await click("订阅源");
  await page.getByLabel("名称", { exact: true }).fill("本地");
  await page
    .locator(".cm-content")
    .fill(
      "- {name: HK-01, type: ss, server: example.org, port: 443, cipher: aes-128-gcm, password: '0012'}",
    );
  await click("创建订阅源");
  await expect(page.locator(".resource-item b")).toHaveText("本地");

  await click("配置");
  await click("新建配置");
  await page.getByLabel("配置名称").fill("日常");
  await page.getByPlaceholder("由客户端决定").fill("6");
  await click("节点集合");
  await click("为所有订阅源创建节点集合");
  await expect(page.getByLabel("集合名称")).toHaveValue("本地");
  await click("代理组");
  await expect(page.getByText("扩展 YAML")).toHaveCount(0);
  await expect(page.getByText("策略参数")).toHaveCount(0);
  await click("添加成员");
  await page
    .locator(".member-picker")
    .getByText("本地", { exact: true })
    .click();
  await click("添加");
  const members = page.locator(".object-panel .member-row");
  await members.last().getByRole("button", { name: "置顶成员" }).click();
  await expect(members.first()).toContainText("本地");
  await members.first().getByRole("button", { name: "置底成员" }).click();
  await expect(members.last()).toContainText("本地");
  await click("分流规则");
  await click("添加 MATCH");
  await expect(page.getByRole("button", { name: "添加 MATCH" })).toBeDisabled();
  await click("解除绑定");
  await click("添加 MATCH");
  await expect(page.locator(".rule-line")).toHaveCount(1);
  await expect(
    page.locator(".rule-choice").filter({ hasText: "MATCH" }),
  ).toHaveCount(0);
  await click("预览MATCH");
  await expect(page.locator(".n-modal pre")).toHaveText("MATCH");
  await page.getByPlaceholder("筛选内容").fill("none");
  await expect(page.locator(".n-modal")).toContainText("没有匹配的内容");
  await click("复制全部");
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(
    "MATCH",
  );
  await page.keyboard.press("Escape");
  await page.getByLabel("规则目标").click();
  await page
    .locator(".n-base-select-option")
    .getByText("PROXY", { exact: true })
    .click();
  await expect(page.getByLabel("规则目标")).toContainText("PROXY");
  await click("预览 YAML");
  await expect(page.locator(".yaml-output")).toContainText("MATCH,PROXY");
  await page.keyboard.press("Escape");
  await click("保存并发布");
  await expect(page.getByRole("status")).toHaveText("发布成功");
  await click("分发与历史");
  await click("发布历史");
  await expect(page.getByText("当前发布", { exact: true })).toBeVisible();
  await click("发布历史");
  const unsavedName = "编辑中".repeat(30);
  await page.getByLabel("配置名称").fill(unsavedName);
  const rebuilt = page.waitForResponse((r) => r.url().endsWith("/rebuild"));
  await click("重新构建");
  expect((await rebuilt).ok()).toBeTruthy();
  await expect(page.getByLabel("配置名称")).toHaveValue(unsavedName);
  await expect(page.getByText("未保存", { exact: true })).toBeVisible();
  await page.getByLabel("配置名称").fill("日常");
  await click("分发");
  await click("创建链接");
  await click("复制链接");
  await expect(page.getByText("链接已复制")).toBeVisible();
  await expect(page.getByLabel("订阅链接", { exact: true })).toHaveCount(0);
  await more(page, "查看链接");
  const url = await page.getByLabel("订阅链接", { exact: true }).inputValue();
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(url);
  await more(page, "隐藏链接");
  const result = await request.get(url);
  expect(result.status()).toBe(200);
  expect(result.headers()["profile-update-interval"]).toBe("6");
  expect(result.headers()["content-disposition"]).not.toContain(".yaml");
  const yaml = await result.text();
  expect(yaml).toContain("HK-01");
  for (const domain of [
    "localhost.ptlogin2.qq.com",
    "localhost.sec.qq.com",
    "localhost.work.weixin.qq.com",
  ])
    expect(yaml).toContain(domain);
  expect(yaml).not.toMatch(
    /external-controller|route-exclude-address|secret:|ecs-override/,
  );
  const headers = { "If-None-Match": result.headers().etag };
  expect((await request.get(url, { headers })).status()).toBe(304);
  await page.keyboard.press("Escape");
  await click("分流规则");
  await click("解除绑定");
  await click("保存并发布");
  await expect(page.getByRole("alert")).toContainText("MATCH");
  expect((await request.get(url)).status()).toBe(200);

  await click("订阅源");

  await more(page, "引用关系");
  await expect(page.locator(".reference-entry")).toHaveCount(1);
  await expect(page.locator(".reference-entry")).toContainText("草稿已发布");
  await page.keyboard.press("Escape");
  await page.getByLabel("节点前缀").fill("VIP-");
  await click("保存订阅源");
  await expect(page.getByRole("status")).toHaveText("已更新");
  const changed = await request.get(url, { headers });
  expect(changed.status()).toBe(200);
  expect(await changed.text()).toContain("VIP-HK-01");
  await click("配置");
  await expect(page.locator(".profile-entry")).toContainText("有未发布修改");
  await page.getByText("日常").click();
  await expect(page.getByLabel("规则目标")).toHaveCount(0);
  await click("返回列表");
  await page.emulateMedia({ colorScheme: "dark" });
  await click("分发");
  const response = page.waitForResponse((r) => r.url().includes("/logs?"));
  await click("访问记录");
  const [log] = await (await response).json();
  const expectedTime = await page.evaluate(
    (t) => new Date(t.endsWith("Z") ? t : t + "Z").toLocaleString(),
    log.created as string,
  );
  await expect(page.locator(".visit time").first()).toHaveText(expectedTime);

  await expect(
    page.locator(".visit").getByText("304", { exact: true }),
  ).toBeVisible();
  const firstVisit = page.locator(".visit").first();
  await expect(firstVisit.locator("p")).toBeHidden();
  await firstVisit.locator("summary").click();
  await expect(firstVisit.locator("p")).toBeVisible();
  for (const width of [375, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 780 });
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(width);
  }
  await expect(page.locator(".shell")).toHaveCSS(
    "background-color",
    "rgb(242, 245, 248)",
  );
  await more(page, "永久吊销");
  await click("确认");
  await expect(page.getByText("已吊销")).toBeVisible();
  expect((await request.get(url, { headers })).status()).toBe(404);
  const label = "第二台设备" + "超长名称".repeat(6);
  await page.getByLabel("备注", { exact: true }).fill(label);
  await click("创建链接");
  await expect(page.locator(".device")).toHaveCount(2);
  await page.setViewportSize({ width: 375, height: 820 });
  const active = page.locator(".device").filter({ hasText: label });
  await active.getByRole("button", { name: "访问记录" }).click();
  await expect(active.getByText("暂无访问记录")).toBeVisible();
  await expect(page.locator(".revoked .visits")).toHaveCount(0);
  await more(page, "查看链接");
  await expect(active.getByLabel("订阅链接", { exact: true })).toBeVisible();
  expect(
    await active.evaluate((x) => x.scrollWidth - x.clientWidth),
  ).toBeLessThanOrEqual(1);
  await page
    .locator(".n-drawer")
    .getByText("共享管理", { exact: true })
    .click();
  await expect(page.locator(".n-drawer .n-empty")).toBeVisible();
  await page
    .locator(".n-drawer")
    .getByText(/订阅链接 · 2/)
    .click();
  await expect(page.getByLabel("订阅链接", { exact: true })).toHaveCount(0);
  const revoked = page.locator(".device.revoked");
  const remove = revoked.getByRole("button", { name: "删除" });
  await expect(active.getByRole("button", { name: "删除" })).toHaveCount(0);
  await revoked.getByRole("button", { name: "访问记录" }).click();
  await expect(revoked.locator(".visit").first()).toBeVisible();
  await remove.click();
  await expect(page.getByText(/已吊销链接及全部访问记录/)).toBeVisible();
  await click("取消");
  await expect(revoked.locator(".visit").first()).toBeVisible();
  await remove.click();
  await click("确认");
  await expect(revoked).toHaveCount(0);
  await expect(active).toBeVisible();
  await page.keyboard.press("Escape");
  await click("分发");
  await expect(active).toBeVisible();
  await expect(page.locator(".device")).toHaveCount(1);
  expect((await request.get(url)).status()).toBe(404);
});
test("出口离线、任务记录与系统备份", async ({ page }) => {
  const click = actions(page);
  await click("系统");
  await page.getByLabel("名称", { exact: true }).fill("家庭网络");
  await click("创建 Agent");
  await expect(page.getByLabel(/Agent Token/)).toHaveValue(/.{40,}/);
  await click("备份数据库");
  await expect(page.getByText(/已备份至数据目录/)).toBeVisible();
  await click("规则碎片");
  await click("新建规则碎片");
  await page.getByLabel("来源类型").click();
  await page
    .locator(".n-base-select-option")
    .getByText("远程", { exact: true })
    .click();
  await expect(page.getByLabel("来源类型")).toContainText("远程");
  await page.getByLabel("名称", { exact: true }).fill("远程规则");
  await page.getByLabel("上游地址").fill("https://example.invalid/demo");
  await page.getByLabel("拉取出口").click();
  await page
    .locator(".n-base-select-option")
    .getByText("家庭网络 · 离线", { exact: true })
    .click();
  await expect(page.getByLabel("拉取出口")).toContainText("家庭网络 · 离线");
  await click("创建规则碎片");
  const remote = page.locator(".resource-editor");
  await expect(remote).toContainText("Agent 离线");
  for (const width of [375, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 840 });
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(width);
    if (width === 768)
      expect(await remote.evaluate((el) => el.clientWidth)).toBeGreaterThan(
        400,
      );
    await expect(remote.getByRole("button", { name: "刷新" })).toBeVisible();
  }

  await click("更多操作");
  await expect(page.getByText("禁用", { exact: true })).toBeVisible();
  await page.keyboard.press("Escape");
  await click("任务");
  await expect(page.getByText("Agent 离线", { exact: true })).toBeVisible();
  await click("概览");
  await expect(page.getByText("家庭网络 · 出口离线")).toBeVisible();
});
test("共享规则与接收者复制", async ({ page }) => {
  const click = actions(page);
  await click("用户");
  await page.getByLabel("用户名").fill("bob");
  await page.getByLabel("初始密码").fill("member-test");
  await click("创建用户");
  await expect(page.getByText("bob", { exact: true })).toBeVisible();
  await click("规则碎片");
  await click("新建规则碎片");
  await page.getByLabel("名称", { exact: true }).fill("公开规则");
  await page.getByLabel("匹配条件").fill("DOMAIN,example.org");
  await click("创建规则碎片");
  const card = page.locator(".n-drawer");
  await more(page, "共享管理");
  await card.getByLabel("接收者").click();
  await page
    .locator(".n-base-select-option")
    .getByText("bob", { exact: true })
    .click();
  await expect(card.getByLabel("接收者")).toContainText("bob");
  await click("确认共享");
  await expect(card.getByText("撤销共享")).toBeVisible();
  await page.keyboard.press("Escape");
  await click("退出");
  await page.getByLabel("用户名").fill("bob");
  await page.getByLabel("密码").fill("member-test");
  await click("登录");
  await click("规则碎片");
  await expect(page.locator(".resource-item").first()).toContainText(
    "共享给我",
  );
  await expect(page.locator(".shared-facts")).toContainText("alice");
  await click("共享管理");
  await page.getByText("共享给我的", { exact: true }).click();
  await expect(page.locator(".share-table")).toContainText("公开规则");
  await click("查看详情");
  await click("修改密码");
  await page.getByLabel("当前密码").fill("member-test");
  await page.getByLabel("新密码").fill("member-updated");
  await click("确认修改");
  await expect(page.getByRole("status")).toHaveText("密码已修改");
  await click("复制规则碎片");
  await expect(page.getByText("公开规则 副本")).toBeVisible();
});
test("共享配置依赖、独立链接与批量撤权", async ({ page }) => {
  async function create(path: string, data: unknown): Promise<string> {
    const { csrf } = await (await page.request.get("/api/auth/session")).json();
    const response = await page.request.post("/api/" + path, {
      headers: { "X-CSRF": csrf },
      data,
    });
    expect(response.ok()).toBeTruthy();
    return response.json();
  }
  const src = await create("sources", {
    name: "共享节点",
    content:
      "- {name: S1, type: ss, server: example.org, port: 443, cipher: aes-128-gcm, password: '0012'}",
  });
  const rule = await create("rulesets", { name: "共享兜底", content: "MATCH" });
  const group = randomUUID(),
    collection = randomUUID();
  const profile = await create("profiles", {
    id: null,
    name: "共享示例",
    version: 0,
    document: {
      schemaVersion: 1,
      baseYaml: "",
      overrideYaml: "",
      sourceIds: [src],
      collections: [
        { id: collection, name: "所有", inputs: [{ kind: "all" }] },
      ],
      groups: [
        {
          id: group,
          name: "代理",
          kind: "normal",
          strategy: "select",
          members: [{ kind: "collection", id: collection }],
        },
      ],
      ruleBindings: [{ rulesetId: rule, target: { kind: "group", id: group } }],
    },
  });
  await create("profiles/" + profile + "/publish?version=1", {});
  const click = actions(page);
  await click("用户");
  await page.getByLabel("用户名").fill("reader");
  await page.getByLabel("初始密码").fill("reader-test");
  await click("创建用户");
  await expect(page.getByText("reader", { exact: true })).toBeVisible();
  await click("配置");
  await page
    .locator(".profile-entry")
    .filter({ hasText: "共享示例" })
    .first()
    .getByRole("button", { name: "分发" })
    .click();
  const drawer = page.locator(".n-drawer");
  await drawer.getByText("共享管理", { exact: true }).click();
  await drawer.getByLabel("接收者").click();
  await page
    .locator(".n-base-select-option")
    .getByText("reader", { exact: true })
    .click();
  await expect(drawer.getByText(/随配置自动授权/)).toBeVisible();
  await click("确认共享");
  await expect(drawer.getByText("撤销共享")).toBeVisible();
  await page.keyboard.press("Escape");
  await click("共享管理");
  const table = page.locator(".share-table");
  await expect(table).toContainText("依赖此资源的配置");
  const source = table.locator("article").filter({
    has: page.getByRole("checkbox", { name: "选择 共享节点 reader" }),
  });
  await source.getByRole("button", { name: "转为手动授权" }).click();
  await expect(source).toContainText("手动授权");
  for (const width of [375, 768, 820, 1024, 1061, 1440]) {
    await page.setViewportSize({ width, height: 840 });
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(width);
  }
  await click("退出");
  await page.getByLabel("用户名").fill("reader");
  await page.getByLabel("密码").fill("reader-test");
  await click("登录");
  await click("订阅链接");
  await expect(drawer.getByText("共享管理")).toHaveCount(0);
  await click("创建链接");
  await expect(drawer.locator(".device")).toHaveCount(1);
  await page.keyboard.press("Escape");
  const copy = await create("profiles/" + profile + "/copy", {});
  await create("profiles/" + copy + "/publish?version=1", {});
  await click("退出");
  await page.getByLabel("用户名").fill("alice");
  await page.getByLabel("密码").fill("local-test-only");
  await click("登录");
  await click("共享管理");
  await table
    .locator("article")
    .filter({
      has: page.getByRole("checkbox", { name: "选择 共享兜底 reader" }),
    })
    .getByRole("button", { name: "撤销共享" })
    .click();
  await click("确认");
  await expect(table).toContainText("缺少依赖授权");
  await click("退出");
  await page.getByLabel("用户名").fill("reader");
  await page.getByLabel("密码").fill("reader-test");
  await click("登录");
  await expect(page.getByText("已暂停分发", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "复制为副本" })).toBeDisabled();
  await click("订阅链接");
  await expect(drawer.locator(".device")).toContainText("已暂停");
  await expect(drawer.getByRole("button", { name: "创建链接" })).toHaveCount(0);
  await page.keyboard.press("Escape");
  await click("分发");
  await expect(drawer).toContainText("已暂停分发");
  await page.keyboard.press("Escape");
  await click("退出");
  await page.getByLabel("用户名").fill("alice");
  await page.getByLabel("密码").fill("local-test-only");
  await click("登录");
  await click("共享管理");
  await page.getByLabel("搜索名称").fill("共享示例");
  await table.getByText(/全选/).click();
  await table.getByRole("button", { name: /批量撤销/ }).click();
  await expect(page.locator(".n-dialog")).toContainText("吊销 1 条");
  await click("确认");
  await expect(table).toHaveCount(0);
  await page.getByLabel("搜索名称").fill("");
  await expect(source).toContainText("手动授权");
  // 暂停分发的副本仍引用手动授权的来源。先收回授权，再删除测试资源。
  await source.getByRole("button", { name: "撤销共享" }).click();
  await expect(page.locator(".n-dialog")).toContainText("清理 1 份配置");
  await click("确认");
  await expect(source).toHaveCount(0);
  const session = await (await page.request.get("/api/auth/session")).json();
  for (const path of [
    "profiles/" + profile,
    "resources/" + src,
    "resources/" + rule,
  ]) {
    const result = await page.request.delete("/api/" + path, {
      headers: { "X-CSRF": session.csrf },
    });
    expect(result.ok()).toBeTruthy();
  }
});
test("侧栏展示已登录会话返回的服务端版本", async ({ page }) => {
  const { serverVersion } = await (
    await page.request.get("/api/auth/session")
  ).json();
  expect(serverVersion).toMatch(/^\d+\.\d+\.\d+/);
  const label = page.locator("aside .server-version");
  await expect(label).toHaveText(serverVersion);
  for (const width of [375, 768, 992, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    if (width >= 992) await expect(label).toBeVisible();
    else await expect(label).toBeHidden();
    await expect(page.locator("aside .logo")).toHaveAttribute(
      "title",
      serverVersion,
    );
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(width);
  }
});
test("下拉框首次选择、键盘操作和固定亮色", async ({ page }) => {
  await page.getByRole("button", { name: "订阅源", exact: true }).click();
  await actions(page)("新建订阅源");
  const select = page.getByLabel("来源类型");
  const menu = page.locator(".n-base-select-menu");
  await expect(page.getByRole("button", { name: /主题/ })).toHaveCount(0);
  await select.click();
  await expect(menu).toBeVisible();
  const light = await menu.evaluate(
    (el) => getComputedStyle(el).backgroundColor,
  );
  await menu.getByText("远程", { exact: true }).click();
  await expect(page.getByLabel("上游地址")).toBeVisible();
  await expect(menu).toBeHidden();
  await page.emulateMedia({ colorScheme: "dark" });
  await select.click();
  await expect(menu).toBeVisible();
  await expect(menu).toHaveCSS("background-color", light);
  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("Enter");
  await expect(select).toContainText("本地");
  await expect(page.getByLabel("上游地址")).toBeHidden();
});
test("配置落地集合与中转组，检查冲突及发布结果", async ({ page }) => {
  const click = actions(page);
  const pick = async (label: string, value: string) => {
    await page.getByLabel(label, { exact: true }).click();
    await page
      .locator(".n-base-select-option:visible")
      .getByText(value, { exact: true })
      .click({ timeout: 5000 });
    await page.keyboard.press("Escape");
    await expect(page.locator(".n-base-select-option:visible")).toHaveCount(0);
  };
  await click("订阅源");
  await click("新建订阅源");
  await page.getByLabel("名称", { exact: true }).fill("测试来源");
  await page
    .locator(".cm-content")
    .fill(
      ["HK-01", "HK-02", "SG-Exit", "Tokyo-Exit"]
        .map(
          (name) =>
            "- {name: " +
            name +
            ", type: ss, server: example.org, port: 443, cipher: aes-128-gcm, password: test}",
        )
        .join("\n"),
    );
  await click("创建订阅源");
  await expect(page.getByText("测试来源", { exact: true })).toBeVisible();
  await click("配置");
  await click("新建配置");
  await page.getByLabel("配置名称").fill("日常上网");
  await click("分流规则");
  await click("新建规则碎片");
  await page.getByLabel("碎片名称").fill("流媒体");
  await page.getByLabel("匹配条件").fill("DOMAIN,media.example");
  await click("创建并关联");
  await click("解除绑定");
  await click("节点集合");
  for (const [name, pattern] of [
    ["香港入口", "^HK-"],
    ["海外落地", "Exit$"],
  ]) {
    await click("新建节点集合");
    await page.getByLabel("集合名称").fill(name);
    await click("添加来源");
    await page
      .locator(".member-picker")
      .getByText("测试来源", { exact: true })
      .click();
    await click("添加");
    await page.getByText("筛选条件", { exact: true }).click();
    await page.getByLabel("包含正则").fill(pattern);
    await expect(page.locator(".result-list>div")).toHaveCount(2);
  }
  await page.getByRole("checkbox", { name: "落地集合（Dialer）" }).check();
  await click("代理组");
  await click("添加成员");
  await page
    .locator(".member-picker")
    .getByText("海外落地", { exact: true })
    .click();
  await click("添加");
  await click("预览 YAML");
  await expect(page.getByRole("alert")).toContainText("请选择中转组");
  await click("保存草稿");
  await expect(page.getByRole("status")).toHaveText("草稿已保存");
  await click("新建代理组");
  await page.getByLabel("组名").fill("香港中转");
  await page.getByRole("checkbox", { name: "中转组", exact: true }).check();
  await click("添加成员");
  await page
    .locator(".member-picker")
    .getByText("香港入口", { exact: true })
    .click();
  await click("添加");
  await click("PROXY");
  await pick("选择中转组", "香港中转");
  await expect(page.locator(".object-panel .error")).toHaveCount(0);
  for (const width of [375, 768, 820, 1024, 1061, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    const landing = page.locator(".member-row:has(.transit-choice) .grow");
    await expect
      .poll(() => landing.evaluate((el) => el.clientWidth))
      .toBeGreaterThan(66);
    await expect(page.locator(".section-tabs .n-tabs-tab--active")).toHaveCSS(
      "box-shadow",
      /inset/,
    );
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(width);
  }
  await click("分流规则");
  await click("新建规则碎片");
  await page.getByLabel("碎片名称").fill("默认出口");
  await page.getByLabel("匹配条件").fill("MATCH");
  await click("创建并关联");
  await pick("规则目标", "PROXY");
  await click("预览 YAML");
  await expect(page.locator(".yaml-output")).toContainText(
    'dialer-proxy: "香港中转"',
  );
  await page.keyboard.press("Escape");
  await click("保存并发布");
  await expect(page.getByRole("status")).toHaveText("发布成功");
  await click("返回列表");
  await page.getByText("日常上网", { exact: true }).click();
  await click("代理组");
  await expect(page.getByLabel("选择中转组")).toContainText("香港中转");
  await click("节点集合");
  await page.locator(".object-list").getByText("海外落地").click();
  await expect(page.getByLabel("选择中转组")).toContainText("香港中转");
  await click("代理组");
  await click("为所有规则碎片创建代理组");
  await expect(
    page.locator(".member-picker").getByText("香港中转"),
  ).toHaveCount(0);
  await page
    .locator(".member-picker")
    .getByText("海外落地", { exact: true })
    .click();
  await page
    .locator(".member-picker")
    .getByText("DIRECT", { exact: true })
    .click();
  await page
    .locator(".picked")
    .getByRole("button", { name: "上移成员" })
    .last()
    .click();
  await page.getByPlaceholder("搜索名称").fill("香港");
  await expect(page.locator(".picked .grow")).toHaveText([
    "DIRECT",
    "海外落地",
  ]);
  await click("创建并关联");
  await expect(page.locator(".object-panel .member-row .grow")).toHaveText([
    "DIRECT",
    "海外落地",
  ]);
  await expect(page.getByLabel("选择中转组")).toContainText("香港中转");
  await expect(
    page.getByRole("button", { name: "为所有规则碎片创建代理组" }),
  ).toBeDisabled();
  await expect(page.locator(".object-list").getByText("默认出口")).toHaveCount(
    0,
  );
});
test("单一预设、信息组默认值与空列表入口", async ({ page }) => {
  const click = actions(page);
  await click("新建配置");
  const base = page.getByLabel("基础 YAML", { exact: true });
  const override = page.getByLabel("覆写 YAML", { exact: true });
  await expect(
    page.getByRole("checkbox", { name: "显示信息组" }),
  ).toBeChecked();
  await expect(page.getByLabel("展示范围")).toContainText("按来源");
  await expect(
    page.getByRole("checkbox", { name: "流量", exact: true }),
  ).toBeChecked();
  await expect(page.getByRole("checkbox", { name: "到期日期" })).toBeChecked();
  await expect(base).toContainText("mixed-port: 7897");
  await override.fill("log-level: warning");
  await base.fill("mode: direct");
  await click("恢复默认基础 YAML");
  await click("取消");
  await expect(base).toContainText("mode: direct");
  await click("恢复默认基础 YAML");
  await click("确认");
  await expect(base).toContainText("mixed-port: 7897");
  await expect(override).toContainText("log-level: warning");
  await page.getByRole("tab", { name: "基础设置" }).focus();
  await page.keyboard.press("ArrowRight");
  await click("新建节点集合");
  await expect(page.getByLabel("集合名称")).toBeVisible();
  await click("代理组");
  await click("移除代理组");
  await click("确认");
  await expect(page.getByText("暂无代理组")).toBeVisible();
  await click("新建代理组");
  await expect(page.getByLabel("组名")).toBeVisible();
  await page.getByLabel("策略", { exact: true }).click();
  await page
    .locator(".n-base-select-option")
    .getByText(/延迟测试/)
    .click();
  await page.getByText("策略参数").click();
  await expect(page.getByText("容差（毫秒）")).toBeVisible();
});
test("连续录入与本地批量部分失败后重试", async ({ page }) => {
  const click = actions(page);
  await click("规则碎片");
  await click("新建规则碎片");
  const name = page.getByLabel("名称", { exact: true });
  await name.fill("连续一");
  await page.getByLabel("输入方式").click();
  await page
    .locator(".n-base-select-option")
    .getByText("DOMAIN", { exact: true })
    .click();
  await page.getByLabel("每行一个值").fill("alpha.example");
  await click("保存并继续添加");
  await expect(name).toBeFocused();
  await expect(name).toHaveValue("");
  await expect(page.getByLabel("每行一个值")).toHaveValue("");
  await expect(
    page.locator(".resource-item").filter({ hasText: "连续一" }),
  ).toHaveCount(1);
  await click("批量添加");
  const rows = page.locator(".batch-entry");
  await rows.first().getByLabel("名称").fill("批量一");
  await rows.first().getByLabel("匹配条件").fill("DOMAIN,one.example");
  await click("添加规则碎片");
  await rows.last().getByLabel("名称").fill("批量二");
  await rows.last().getByLabel("匹配条件").fill("错误");
  await click("全部创建");
  await expect(rows).toHaveCount(1);
  await expect(rows.getByLabel("名称")).toHaveValue("批量二");
  await expect(rows.getByRole("alert")).toBeVisible();
  await rows.getByLabel("匹配条件").fill("DOMAIN,two.example");
  await click("全部创建");
  await expect(
    page.locator(".resource-item").filter({ hasText: "批量一" }),
  ).toHaveCount(1);
  await expect(
    page.locator(".resource-item").filter({ hasText: "批量二" }),
  ).toHaveCount(1);
  await page.setViewportSize({ width: 375, height: 800 });
  await click("返回列表");
  await page.getByPlaceholder("搜索名称").fill("批量一");
  await page.locator(".resource-item").click();
  await expect(page.getByLabel("匹配条件")).toHaveValue("DOMAIN,one.example");
});
test("远程批量解析、单独设置、后台刷新", async ({ page }) => {
  const click = actions(page);
  await click("系统");
  await page.getByLabel("名称", { exact: true }).fill("批量出口");
  await click("创建 Agent");
  await expect(page.getByLabel(/Agent Token/)).toHaveValue(/.{40,}/);
  await click("规则碎片");
  await click("批量添加");
  await page.locator(".batch-body").getByText("远程", { exact: true }).click();
  const defaults = page.locator(".batch-defaults");
  const chooseOption = (text: string) =>
    page
      .locator(".n-base-select-option:visible")
      .getByText(text, { exact: true })
      .click();
  await expect(defaults.getByLabel("更新计划")).toContainText("仅手动");
  await defaults.getByLabel("更新计划").click();
  await chooseOption("按间隔");
  await defaults.getByLabel("执行分钟").click();
  await chooseOption("05 分");
  await page.getByLabel("拉取出口").click();
  await page
    .locator(".n-base-select-option")
    .getByText("批量出口 · 离线")
    .click();
  await page
    .getByLabel("上游地址")
    .fill(
      "https://example.invalid/policyA.yaml?token=test\nhttps://example.invalid/policyB.list",
    );
  await click("解析地址");
  const entries = page.locator(".batch-entry");
  await expect(entries.first().getByLabel("名称")).toHaveValue("policyA");
  await entries.last().getByText("单独设置").click();
  await entries.last().getByLabel("更新计划").click();
  await chooseOption("每周");
  await entries.last().getByText("周四").click();
  await expect(
    entries.last().getByLabel("更新时间").locator("input"),
  ).toHaveValue("00:05");
  const bodies: string[] = [];
  page.on("request", (r) => {
    if (r.url().endsWith("/api/rulesets/remote") && r.method() === "POST")
      bodies.push(r.postDataJSON().cron);
  });
  await click("全部创建");
  await expect(page.locator(".resource-editor")).toContainText("Agent 离线");
  expect(bodies).toEqual(["5 */6 * * *", "5 0 * * 1,4"]);
  await page.locator(".resource-item").filter({ hasText: "policyB" }).click();
  await expect(page.getByLabel("更新计划")).toContainText("每周");
  await expect(
    page.getByRole("button", { name: "周四", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");
  const weeklyWidth = (await page.getByLabel("更新时间").boundingBox())!.width;
  await page.getByLabel("更新计划").click();
  await chooseOption("每天");
  expect((await page.getByLabel("更新时间").boundingBox())!.width).toBeCloseTo(
    weeklyWidth,
    0,
  );
  await page.getByLabel("更新计划").click();
  await chooseOption("每月");
  await page.getByLabel("每月日期").click();
  await chooseOption("最后一天");
  await page.setViewportSize({ width: 375, height: 800 });
  await expect(page.getByLabel("每月日期")).toContainText("最后一天");
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
    .toBeLessThanOrEqual(375);
  const time = page.getByLabel("更新时间").locator("input");
  await time.fill("08:30");
  await time.press("Enter");
  await expect(time).toHaveValue("08:30");
  const saved = page.waitForResponse(
    (r) => r.request().method() === "PUT" && r.url().endsWith("/remote"),
  );
  await click("保存规则碎片");
  const res = await saved;
  expect(res.ok()).toBe(true);
  expect(res.request().postDataJSON().cron).toBe("30 8 L * *");
  await page.getByLabel("更新计划").click();
  await chooseOption("仅手动");
  await expect(page.getByLabel("时区")).toHaveCount(0);
});
test("远程订阅保留复杂计划，支持选择时区和每天定时", async ({ page }) => {
  const click = actions(page);
  const cron = "15 30 8 * * 1-5";
  const { csrf } = await (await page.request.get("/api/auth/session")).json();
  const response = await page.request.post("/api/sources/remote", {
    headers: { "X-CSRF": csrf },
    data: {
      name: "工作日订阅",
      url: "https://example.invalid/week",
      cron,
      zone: "UTC",
    },
  });
  expect(response.ok()).toBeTruthy();
  const id = await response.json();
  await page.reload();
  await click("订阅源");
  await page
    .locator(".resource-item")
    .filter({ hasText: "工作日订阅" })
    .click();
  const frequency = page.getByLabel("更新计划");
  await expect(frequency).toContainText("保留原计划");
  await page.getByLabel("名称", { exact: true }).fill("定时订阅");
  async function save() {
    const saved = page.waitForResponse(
      (r) =>
        r.request().method() === "PUT" &&
        r.url().endsWith(`/sources/${id}/remote`),
    );
    await click("保存订阅源");
    const res = await saved;
    expect(res.ok()).toBeTruthy();
    await expect(
      page.getByRole("button", { name: "取消", exact: true }),
    ).toBeDisabled();
    return res.request().postDataJSON();
  }
  expect((await save()).cron).toBe(cron);
  const width = (await frequency.boundingBox())!.width;
  await frequency.click();
  await page
    .locator(".n-base-select-option")
    .getByText("每天", { exact: true })
    .click();
  const zone = page.getByLabel("时区");
  expect((await frequency.boundingBox())!.width).toBeCloseTo(width, 0);
  expect((await zone.boundingBox())!.width).toBeCloseTo(width, 0);
  await zone.click();
  await page.keyboard.type("Shanghai");
  await page
    .locator(".n-base-select-option")
    .getByText("Asia/Shanghai", { exact: true })
    .click();
  expect(await save()).toMatchObject({
    cron: "0 0 * * *",
    zone: "Asia/Shanghai",
  });
  await expect(frequency).toContainText("每天");
  await expect(zone).toContainText("Asia/Shanghai");
});
test("批量编辑订阅源，跨搜索结果选择并仅更新计划", async ({ page }) => {
  const click = actions(page);
  const { csrf } = await (await page.request.get("/api/auth/session")).json();
  for (const [name, zone] of [
    ["甲订阅", "UTC"],
    ["乙订阅", "Asia/Shanghai"],
  ]) {
    const response = await page.request.post("/api/sources/remote", {
      headers: { "X-CSRF": csrf },
      data: { name, url: "https://example.invalid/test", zone },
    });
    expect(response.ok()).toBeTruthy();
  }
  await page.reload();
  await click("订阅源");
  await click("批量编辑");
  const modal = page.locator(".batch-edit");
  const query = modal.getByPlaceholder("搜索名称");
  await query.fill("甲订阅");
  await modal.getByText("全选搜索结果").click();
  await query.fill("乙订阅");
  await modal.getByText("乙订阅").click();
  await expect(modal).toContainText("已选 2");
  await expect(modal).not.toContainText("规则格式");
  await expect(modal).not.toContainText("镜像加速");
  await expect(
    modal.locator(".change").filter({ hasText: "时区" }),
  ).toContainText("多个值");
  await modal.getByText("更新计划", { exact: true }).click();
  await modal.locator('.n-select[aria-label="更新计划"]').click();
  await page
    .locator(".n-base-select-option")
    .getByText("每周", { exact: true })
    .click();
  await modal.getByText("周五").click();
  await expect(modal).toContainText("修改 2 项 · 重新拉取 0 项");
  const timezone = modal.getByRole("checkbox", { name: "时区" });
  await timezone.click();
  await expect(modal.getByRole("button", { name: "应用修改" })).toBeDisabled();
  await timezone.click();
  await page.setViewportSize({ width: 375, height: 800 });
  expect(await modal.evaluate((el) => el.scrollWidth - el.clientWidth)).toBe(0);
  const saved = page.waitForResponse(
    (r) =>
      r.request().method() === "PATCH" && r.url().endsWith("/resources/remote"),
  );
  await click("应用修改");
  const res = await saved;
  expect(res.request().postDataJSON()).toEqual({
    ids: expect.any(Array),
    source: true,
    cron: "0 0 * * 1,5",
  });
  expect((await res.json()).tasks).toEqual({});
  await expect(modal).toBeHidden();
});
test("从列表删除未发布配置", async ({ page }) => {
  const click = actions(page);
  await click("新建配置");
  await page.getByLabel("配置名称").fill("临时草稿");
  await click("保存草稿");
  await expect(page.getByRole("status")).toHaveText("草稿已保存");
  await click("返回列表");
  const row = page.locator(".profile-entry").filter({ hasText: "临时草稿" });
  await expect(row).toContainText("未发布");
  await row.getByRole("button", { name: "删除" }).click();
  await click("取消");
  await expect(row).toHaveCount(1);
  await row.getByRole("button", { name: "删除" }).click();
  await click("确认");
  await expect(row).toHaveCount(0);
});
test("镜像预览、批量匹配、切换与删除", async ({ page }) => {
  const click = actions(page);
  const option = async (label: string) =>
    page
      .locator(".n-base-select-menu:visible")
      .last()
      .locator(".n-base-select-option")
      .getByText(label, { exact: true })
      .click();
  const original = "https://rules.example.org/";
  const cdn = "https://cdn.example.org/";
  await click("系统");
  await click("添加镜像");
  await page.getByLabel("镜像名称").fill("自建镜像");
  await page.getByLabel("原始前缀").fill(original);
  await page.getByLabel("替换前缀").fill(cdn + original);
  await page.getByLabel("测试地址").fill(original + "a.list");
  await expect(page.locator(".mirror-preview")).toContainText(
    cdn + original + "a.list",
  );
  await click("保存镜像");
  const record = page.locator(".mirror-record").filter({ hasText: "自建镜像" });
  await expect(record).toBeVisible();
  await page.getByLabel("名称", { exact: true }).fill("镜像出口");
  await click("创建 Agent");
  await expect(page.getByLabel(/Agent Token/)).toHaveValue(/.{40,}/);
  await click("规则碎片");
  await click("批量添加");
  await page.locator(".batch-body").getByText("远程", { exact: true }).click();
  await page.getByLabel("拉取出口").click();
  await option("镜像出口 · 离线");
  await page.getByLabel("镜像加速").click();
  await option("自建镜像");
  await page
    .getByLabel("上游地址")
    .fill(
      original +
        "first.list\n" +
        original +
        "second.list\nhttps://other.example.org/third.list",
    );
  await click("解析地址");
  const entries = page.locator(".batch-entry");
  await expect(entries.first()).toContainText("自建镜像");
  await expect(entries.last()).toContainText("不使用镜像");
  await entries.nth(1).getByText("单独设置").click();
  await entries.nth(1).getByLabel("镜像加速").click();
  await option("不使用");
  await click("全部创建");
  const first = page.locator(".resource-item").filter({ hasText: "first" });
  await expect(first).toContainText("自建镜像");
  await expect(page.locator(".resource-editor")).toContainText("Agent 离线");
  await expect(page.getByLabel("上游地址")).toHaveValue(
    original + "first.list",
  );
  await expect(page.locator(".mirror-preview")).toContainText(
    cdn + original + "first.list",
  );
  await page.getByLabel("上游地址").fill("https://other.example.org/file.list");
  await expect(page.getByLabel("镜像加速")).toContainText("不使用");
  await click("取消");
  await click("确认");
  await click("批量编辑");
  const modal = page.locator(".batch-edit");
  for (const name of ["first", "second", "third"])
    await modal.getByText(name, { exact: true }).click();
  await modal.getByText("镜像加速", { exact: true }).click();
  await modal.locator('.n-select[aria-label="镜像加速"]').click();
  await option("自建镜像");
  await modal.getByText(/1 项不匹配/).click();
  await expect(modal.locator("details")).toContainText("third");
  await expect(modal).toContainText("修改 1 项 · 重新拉取 1 项");
  await click("应用修改");
  await expect(
    page.locator(".resource-item").filter({ hasText: "自建镜像" }),
  ).toHaveCount(2);
  await click("批量编辑");
  await expect(modal.getByRole("button", { name: "应用修改" })).toBeDisabled();
  await modal.getByText("second", { exact: true }).click();
  await modal.getByText("镜像加速", { exact: true }).click();
  await modal.locator('.n-select[aria-label="镜像加速"]').click();
  await option("清除镜像");
  await click("应用修改");
  await expect(
    page.locator(".resource-item").filter({ hasText: "自建镜像" }),
  ).toHaveCount(1);
  await click("系统");
  await record.getByText("编辑").click();
  await page.getByLabel("替换前缀").fill(cdn);
  await click("保存镜像");
  await click("确认");
  await expect(record).not.toContainText(cdn + original);
  await record.getByText("删除").click();
  await expect(page.getByText(/关联的 1 个规则碎片/)).toBeVisible();
  await click("确认");
  await expect(record).toHaveCount(0);
  await click("规则碎片");
  await first.click();
  await expect(page.getByLabel("上游地址")).toHaveValue(
    original + "first.list",
  );
  await expect(page.locator(".mirror-preview")).toHaveCount(0);
});

test("YAML 块缩进、注释、换行与键盘移出", async ({ page }) => {
  await actions(page)("新建配置");
  const field = page.getByLabel("覆写 YAML", { exact: true });
  const read = () => field.locator(".cm-line").allTextContents();
  const lines = ["dns:", "  enable: true", "  ipv6: false"];
  await field.fill(lines.join("\n"));
  await field.press("Control+a");
  await field.press("Tab");
  expect(await read()).toEqual(lines.map((s) => "  " + s));
  await field.press("Shift+Tab");
  expect(await read()).toEqual(lines);
  await field.press("Control+/");
  expect(await read()).toEqual(lines.map((s) => "# " + s));
  await field.press("Control+/");
  expect(await read()).toEqual(lines);
  await field.press("Control+End");
  await field.press("Enter");
  await page.keyboard.type("prefer-h3: false");
  expect(await read()).toEqual([...lines, "  prefer-h3: false"]);
  await field.press("Escape");
  await page.keyboard.press("Tab");
  await expect(field).not.toBeFocused();
});

test("YAML 格式化、撤销、错误定位及全屏编辑", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await actions(page)("新建配置");
  const field = page.getByLabel("覆写 YAML", { exact: true });
  const editor = page.locator(".editor").filter({ has: field });
  const lines = field.locator(".cm-line");
  const original = ["dns:", "    enable:   true"];
  await field.fill(original.join("\n"));
  await expect(editor.locator(".cm-editor")).toHaveCSS(
    "background-color",
    "rgb(255, 255, 255)",
  );
  await field.press("Shift+Alt+f");
  expect((await lines.allTextContents())[1]).toBe("  enable: true");
  await field.press("Control+z");
  expect(await lines.allTextContents()).toEqual(original);
  await editor.getByRole("button", { name: "格式化" }).click();
  expect((await lines.allTextContents())[1]).toBe("  enable: true");
  await field.press("Control+z");
  expect(await lines.allTextContents()).toEqual(original);

  const invalid = ["dns:", "  enable: true", "  enable: false"];
  await field.fill(invalid.join("\n"));
  const error = editor.getByRole("button", {
    name: /第 3 行，第 3 列 · 键名重复/,
  });
  await expect(error).toBeVisible();
  await editor.getByRole("button", { name: "格式化" }).click();
  expect(await lines.allTextContents()).toEqual(invalid);
  await expect(field).toBeFocused();
  await page.keyboard.type("new-");
  await expect(error).toHaveCount(0);
  await expect(lines.last()).toHaveText("new-enable: false");

  await editor.getByRole("button", { name: "全屏编辑" }).click();
  const dialog = page.getByRole("dialog", { name: "覆写 YAML · 全屏" });
  await expect(dialog).toBeVisible();
  await expect(field).toBeFocused();
  await page.keyboard.type("test-");
  await page.keyboard.press("Escape");
  await expect(dialog).toBeHidden();
  await expect(field).toBeFocused();
  await expect(lines.last()).toHaveText("new-test-enable: false");
  await expect(page.getByLabel("基础 YAML", { exact: true })).toContainText(
    "mixed-port: 7897",
  );
});

test("节点 YAML 工具栏、调高编辑区及退出全屏", async ({ page }) => {
  const click = actions(page);
  await click("订阅源");
  await click("新建订阅源");
  const field = page.getByLabel("节点 YAML", { exact: true });
  const body = page.locator(".editor-body");
  await field.fill("- name:  test\n  port:  443");
  await field.press("Control+a");
  await click("增加缩进");
  const lines = field.locator(".cm-line");
  expect(await lines.allTextContents()).toEqual([
    "  - name:  test",
    "    port:  443",
  ]);
  await click("减少缩进");
  await click("格式化");
  expect((await lines.allTextContents()).slice(0, 2)).toEqual([
    "- name: test",
    "  port: 443",
  ]);
  await body.scrollIntoViewIfNeeded();
  const box = (await body.boundingBox())!;
  const x = box.x + box.width - 4;
  const y = box.y + box.height - 4;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x, y + 45, { steps: 5 });
  await page.mouse.up();
  const height = (await body.boundingBox())!.height;
  expect(height).toBeGreaterThan(box.height);
  await click("全屏编辑");
  await click("退出全屏");
  expect((await body.boundingBox())!.height).toBe(height);
  await page.setViewportSize({ width: 320, height: 720 });
  await expect(page.locator(".editor-bar")).toHaveCSS("height", "44px");
});

test("长侧栏独立滚动，代理组置顶置底后保留选择", async ({ page }) => {
  const click = actions(page);
  await click("新建配置");
  await click("代理组");
  for (let i = 0; i < 16; i++) await click("新建代理组");
  await page.getByLabel("组名").fill("末组");
  const list = page.locator(".object-list .sort");
  await expect
    .poll(() => list.evaluate((el) => el.scrollTop))
    .toBeGreaterThan(0);
  await expect(page.getByLabel("组名")).toBeInViewport();
  await click("置顶组");
  await expect(list.locator("button").first()).toContainText("末组");
  await expect(page.getByRole("button", { name: "置顶组" })).toBeDisabled();
  await click("置底组");
  await expect(list.locator("button").last()).toContainText("末组");
  await expect(page.getByLabel("组名")).toHaveValue("末组");
});

test("规则置底保留末尾 MATCH", async ({ page }) => {
  const click = actions(page);
  await click("新建配置");
  await click("分流规则");
  await click("添加 MATCH");
  for (const name of ["alpha", "beta"]) {
    await click("新建规则碎片");
    await page.getByLabel("碎片名称").fill(name);
    await page.getByLabel("匹配条件").fill("DOMAIN," + name + ".example");
    await click("创建并关联");
  }
  const rows = page.locator(".rule-line");
  await rows.first().getByRole("button", { name: "置底规则" }).click();
  await expect(rows.nth(1)).toContainText("alpha");
  await expect(rows.last()).toContainText("MATCH");
  await page.setViewportSize({ width: 375, height: 800 });
  await rows.nth(1).getByRole("button", { name: "置顶规则" }).click();
  await expect(rows.first()).toContainText("alpha");
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth),
  ).toBeLessThanOrEqual(375);
});

test("创建期间继续编辑时保留修改并保存到原条目", async ({ page }) => {
  const click = actions(page);
  await click("规则碎片");
  await click("新建规则碎片");
  await page.getByLabel("名称", { exact: true }).fill("延迟创建");
  const body = page.getByLabel("匹配条件");
  await body.fill("DOMAIN,first.example");
  let release!: () => void;
  const pending = new Promise<void>((resolve) => (release = resolve));
  await page.route("**/api/rulesets", async (route) => {
    await pending;
    await route.continue();
  });
  const started = page.waitForRequest("**/api/rulesets");
  await click("保存并继续添加");
  await started;
  await body.fill("DOMAIN,second.example");
  release();
  await expect(page.locator(".resource-editor h2")).toContainText(
    "编辑规则碎片未保存",
  );
  await expect(body).toHaveValue("DOMAIN,second.example");
  await click("保存规则碎片");
  await expect(page.locator(".resource-editor h2")).not.toContainText("未保存");
  await expect(
    page.locator(".resource-item").filter({ hasText: "延迟创建" }),
  ).toHaveCount(1);
});

test("修改草稿时取消尚未完成的 YAML 预览", async ({ page }) => {
  const click = actions(page);
  await click("新建配置");
  await click("分流规则");
  await click("添加 MATCH");
  await page.route("**/api/profiles/preview", async (route) => {
    await page.getByLabel("配置名称").fill("已修改");
    await route.continue();
  });
  const canceled = page.waitForEvent("requestfailed", (r) =>
    r.url().endsWith("/profiles/preview"),
  );
  await click("预览 YAML");
  await canceled;
  await expect(page.locator(".yaml-output")).toHaveCount(0);
});

test("任务刷新只取名称和日志，筛选只取日志", async ({ page }) => {
  const click = actions(page);
  const paths: string[] = [];
  page.on("request", (request) => {
    const path = new URL(request.url()).pathname;
    if (path.startsWith("/api/")) paths.push(path);
  });
  await click("任务");
  await expect
    .poll(() => paths.slice().sort())
    .toEqual(["/api/catalog/objects", "/api/tasks"]);
  await expect(page.locator(".record-list .n-spin")).toHaveCount(0);
  paths.length = 0;
  await click("刷新状态");
  await expect
    .poll(() => paths.slice().sort())
    .toEqual(["/api/catalog/objects", "/api/tasks"]);
  paths.length = 0;
  await click("筛选");
  await expect.poll(() => paths).toEqual(["/api/tasks"]);
});
