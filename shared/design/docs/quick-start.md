# Quick Start

## 1. Install

Run `AgentNet-Setup-1.1.0.exe`. Windows asks for administrator permission once. Accept it: Setup needs it to register the guard task and apply the network rules.

## 2. Run from the Start Menu

Open **AgentNet** from the Start Menu. A shield appears in the tray (click `^` if it is hidden). A green shield with a check means **ON**.

## 3. Set the proxy

Right-click the shield and choose **Settings**. Under **Connection**, enter the local proxy as `host:port` (default `127.0.0.1:10808`) and press **Test**. You should see "Listening". Press **Save**.

## 4. Choose protected apps

In **Settings → Protected apps**, switch on the apps AgentNet should keep inside the tunnel. Antigravity is on by default. Add Chrome, Claude, Codex or any app by name and process name. If a protected app connects outside the tunnel, the kill-switch blocks it and the dashboard shows **Unblock**.

> **Check it.** Tray menu → **Run doctor**. Every line should say `PASS`.
