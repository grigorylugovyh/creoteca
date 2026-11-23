(t, p, ctx) => ({
  letterSpacing: t >= 1 && p.finalTracking === 0 ? null : p.startTracking + (p.finalTracking - p.startTracking) * t,
  opacity: p.startOpacity + (1 - p.startOpacity) * t,
  blur: p.blur * ctx.fontSize * (1 - t),
})
