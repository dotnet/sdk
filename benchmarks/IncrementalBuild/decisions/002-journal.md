# 002: Drain notifications at the request boundary

Accepted as an opt-in Linux experiment, 2026-12-29.

The first driver hashed every project file, generated input and output before
each request, then again after a compile. The [200-project run](../results/scan200.csv)
missed both latency gates. Comparing only sizes and mtimes is not acceptable:
a same-length edit with the timestamp restored must rebuild.

Use one nonblocking inotify queue per session. Subscribe before enumerating
each directory. Drain synchronously on each request, coalesce paths, and
hash their current contents rather than guessing what a sequence of rename
events means. Keep probing shared ancestor config files without watching
unrelated files outside the project trees. Validate again after compilation.
This avoids both a debounce delay and the race where a worker has not yet
dispatched an asynchronous FileSystemWatcher callback.

The queue is not a durable change log. Lost watches, overflow, changes in
directory topology or unsupported inputs invalidate the plan. If registration
fails, keep the scan path. Never count that path as a journal result.
The contract excludes concurrent edits, mmap, external hard-link writes,
network shares and mount changes. Use full scans when unsure.

The goal is to make the steady-state no-op independent of the number of
source files, not to avoid the cost of materializing real outputs.
