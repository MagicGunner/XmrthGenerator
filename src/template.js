// xmrth 手动切换版。仅指定桌面进程使用 AI-Exit，浏览器的 AI 网站遵循订阅原规则。
// xmrth local extension. Keep the provider's groups, DNS, and default rules.
function main(config, profileName) {
  const priority = [
    "PROCESS-NAME,SSRRAY.exe,DIRECT",
    "PROCESS-NAME,tailscaled.exe,DIRECT",
    "PROCESS-NAME,tailscale.exe,DIRECT",
    "PROCESS-NAME,tailscale-ipn.exe,DIRECT",
    "PROCESS-NAME,mstsc.exe,DIRECT",
    "PROCESS-NAME,msrdc.exe,DIRECT",
    "DOMAIN-SUFFIX,tailscale.com,DIRECT",
    "DOMAIN-SUFFIX,tailscale.io,DIRECT",
    "DOMAIN-SUFFIX,ts.net,DIRECT",
    "IP-CIDR,127.0.0.0/8,DIRECT,no-resolve",
    "IP-CIDR,100.64.0.0/10,DIRECT,no-resolve",
    "IP-CIDR,10.0.0.0/8,DIRECT,no-resolve",
    "IP-CIDR,172.16.0.0/12,DIRECT,no-resolve",
    "IP-CIDR,192.168.0.0/16,DIRECT,no-resolve",
    "IP-CIDR6,fd7a:115c:a1e0::/48,DIRECT,no-resolve",
    "IP-CIDR6,::1/128,DIRECT,no-resolve",
    "PROCESS-NAME,ChatGPT.exe,AI-Exit",
    "PROCESS-NAME,codex.exe,AI-Exit",
    "PROCESS-NAME,Gemini.exe,AI-Exit",
    "PROCESS-NAME,GeminiConnector.exe,AI-Exit",
    "PROCESS-NAME,GeminiAppLauncher.exe,AI-Exit",
    "PROCESS-NAME,Antigravity.exe,AI-Exit",
    "PROCESS-PATH-REGEX,(?i)[\\\\/]antigravity[\\\\/]resources[\\\\/]bin[\\\\/]language_server\\.exe$,AI-Exit"
];
  // 本机 Tailscale 对端的直连地址。换网络或公网 IP 变化后重新生成。
  const peerRoutes = __ROUTES__;
  const excluded = ["100.64.0.0/10","fd7a:115c:a1e0::/48","10.0.0.0/8","172.16.0.0/12","192.168.0.0/16"].concat(peerRoutes);
  function appendUnique(list, extras) {
    const result = (list || []).slice();
    for (const item of extras) if (!result.includes(item)) result.push(item);
    return result;
  }
  config["find-process-mode"] = "always";
  config.proxies = (config.proxies || []).filter(p => p.name !== "SSRRAY");
  config.proxies.push({name:"SSRRAY",type:"socks5",server:"127.0.0.1",port:__PORT__,udp:true});
  const groups = (config["proxy-groups"] || []).filter(g => g.name !== "AI-Exit");
  const choices = ["SSRRAY"];
  if (groups.some(g => g.name === "🤖AI服务")) choices.push("🤖AI服务");
  groups.push({name:"AI-Exit",type:"select",proxies:choices});
  config["proxy-groups"] = groups;
  const tun = config.tun || {};
  tun["route-exclude-address"] = appendUnique(tun["route-exclude-address"], excluded);
  config.tun = tun;
  if (config.dns && config.dns["fake-ip-filter-mode"] !== "whitelist") {
    config.dns["fake-ip-filter"] = appendUnique(config.dns["fake-ip-filter"], ["+.ts.net","+.tailscale.com","+.tailscale.io"]);
  }
  config.rules = priority.concat((config.rules || []).filter(r => !priority.includes(r)));
  return config;
}
