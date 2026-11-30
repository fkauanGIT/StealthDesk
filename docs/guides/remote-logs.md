# Viewing a device's logs

Read a device's own log files from the browser, without touching it in person.

## Who may use it

Takes the `device.logs.read` permission on the device, on a device group it is in, or on the whole tenant. The
**Device Superuser** preset includes it. [Permissions](../explanation/permissions.md) explains how grants and
denies combine.

## What's there to see

Two kinds of log, both already written by the device for its own troubleshooting, kept for 7 days and rolled over
daily:

- The agent's own log, grouped as **Agent**
- Each desktop client session that ran on the device, grouped as **Desktop client**

Nothing else: this isn't a general file browser, which is what the [file manager](file-manager.md) is for.

## Viewing a log file

1. Open the device from **Devices**, then choose **Logs**, at the top right. It shows only to people who may read
   that device's logs, and only while it's online.
2. Pick a file from either group to see its content.
3. Type in the filter box to narrow it to matching lines, or choose **Download** to save the whole file.
