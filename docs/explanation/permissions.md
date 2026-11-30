# Permissions

Permissions decide what each person, script and agent install can do, and let each tenant run itself.

## Who receives them

Permissions are allowed or denied to a user, a user group, a personal access token or a service account. Personal
access tokens and service accounts let scripts use the API with their own, limited permissions, so a script never
needs a person's password.

## Where they apply

A permission is granted at server, tenant, device group or device scope. Device permissions granted on a device group
reach every device in it, and a device can be in several groups.

## A deny always wins

Wherever it comes from, a deny always wins: a user allowed to read every device of the tenant but denied one device
doesn't see that device, even through a group that allows it. Presets such as Tenant Administrator and Self Service
group the usual permissions.

## The terminal

`device.terminal.use` lets someone open a [terminal](../guides/terminal.md) on a device and run commands there, as the
agent's account: **LocalSystem** for an agent installed as a service, so as much as an administrator of the machine
can. It is separate from reading the device (`device.read`), is part of the **Device Superuser** preset, and is checked
again on every command, so a deny takes effect on the next line typed. Give it only to people trusted with the
devices' administrator passwords, on the devices or device groups they look after rather than the whole tenant.

## Remote control

`device.remote-control.connect` lets someone see a device's desktop in a [remote control](../guides/remote-control.md)
session; `device.remote-control.interact` adds the mouse and keyboard, without which a session is view-only.
`device.remote-control.elevated-desktop` follows the device onto secure screens such as UAC; `device.ctrl-alt-del.send`
sends that key sequence; `device.clipboard.read` and `device.clipboard.write` move clipboard text each way;
`device.remote-control.block-input` blocks the device's own mouse and keyboard while the session is open;
`device.desktop-preview.read` shows a still picture of the desktop before a session even opens. Each is separate from
reading the device (`device.read`) and from each other, and all are part of the **Device Superuser** preset.

## File manager

`device.file-manager.read` lets someone browse a device's filesystem in the [file manager](../guides/file-manager.md),
as the agent's account: the same reach as the terminal, with no sandboxing of where it may look. `device.file-manager.write`
lets them upload into it, separately. Both are separate from reading the device (`device.read`) and from the
terminal and remote control permissions, and are part of the **Device Superuser** preset.

## Power management

`device.power.manage` lets someone [restart or shut down](../guides/power-management.md) an online device. It is
separate from reading the device (`device.read`) and from the terminal, remote control and file manager
permissions, and is part of the **Device Superuser** preset.

## Waking a device

`device.wake.send` lets someone [wake an offline device](../guides/wake-on-lan.md) over the network. Checked
against the target device, even while it's offline; it is separate from `device.power.manage` and from reading the
device, and is part of the **Device Superuser** preset.

## Remote logs

`device.logs.read` lets someone [view or download a device's own log files](../guides/remote-logs.md): the
agent's own rolling daily log, and any desktop client session's. Separate from reading the device (`device.read`)
and from the other device permissions, and part of the **Device Superuser** preset.

## Where they are checked

Every API route and dashboard hub method checks its permission, and the device list, each device and live updates
agree on what a user may read. Every permission change is kept in an authorization log, per tenant and for the server,
for `AuthorizationLogs:RetentionDays`.

Tenants manage their users, invites, user groups, device groups and settings; server administrators manage tenants
and a server-wide alert. Every route is tested with and without its permission and from another tenant.
