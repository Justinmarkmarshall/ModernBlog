Admin creates draft
    ↓
Draft stored in PostgreSQL
    ↓
Admin publishes it
    ↓
Public route /blog/{slug}
    ↓
Markdown rendered as sanitised HTML

There are 2 DBContexts, the AppDbContext conatins all of the Identity stuff, and the BlogsDbContext contains all the blog stuff.


## Deployment

Rancher Desktop Envoy gateway

helm install modernblog .\helm\modernblog --values .\helm\modernblog\values-dev.yaml -n mb

add modernblog.local to hosts file

### Upgrading an existing deployment

```
helm upgrade modernblog .\helm\modernblog -n mb
```

`image.tag` is `latest` with `pullPolicy: Always`, but the pull only happens when a pod is **created**. `helm upgrade` only recreates the pod when the rendered Deployment changes; if nothing in the chart changed, the existing pod keeps running the old image. Force a new pod (and a fresh pull) with:

```
kubectl rollout restart deployment/modernblog -n mb
kubectl rollout status deployment/modernblog -n mb
```

The Deployment uses the `Recreate` strategy, so the old pod stops before the new one starts (SQLite on a shared PVC). Expect a short outage during a rollout.

### Manual deployment checks

1. **Get the digest from the build.** The `Build and Push` GitHub Actions run (build-and-push stage) prints the digest of the image it pushed to `ghcr.io/justinmarkmarshall/modernblog`. Use that digest, not one from a local build or an older run. For example:

   ```
   sha256:d88f9ad45f7a452e958eb400334a6e8cc17850fcf156c7612db234aabe213ac5
   ```

2. **Compare it with the running pod.**

   ```
   kubectl get pods -n mb -l app.kubernetes.io/name=modernblog
   kubectl get pod <pod-name> -n mb -o jsonpath='{.status.containerStatuses[*].imageID}{"\n"}'
   ```

   The `imageID` should end with the digest from step 1. If it doesn't, the pod is still running an older image. Check the pod's age (`kubectl get pod`) to confirm it was recreated after the build finished, then run `kubectl rollout restart deployment/modernblog -n mb` and check again.

3. **Check the rollout and probes.**

   ```
   kubectl get deployment modernblog -n mb -o jsonpath='{.spec.strategy.type}'   # Recreate
   kubectl describe pod -n mb -l app.kubernetes.io/name=modernblog                # Startup/Liveness/Readiness -> /health
   kubectl get pods -n mb                                                         # 0 restarts
   ```

4. **Check the app.** `/health` should return `200 OK`.

If a pod is stuck on a stale EF Core `__EFMigrationsLock` row, delete that row from the SQLite database on the `modernblog-data` PVC before restarting.