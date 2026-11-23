(t, p, ctx) => ({ rotateX: -p.angle * (1 - t), y: p.lift * ctx.height * (1 - t), opacity: p.fade ? Math.min(1, t * 1.4) : 1 })
