(t, p, ctx) => ({ x: -p.distance * ctx.width * (1 - t), opacity: p.fade ? Math.min(1, t * 2) : 1 })
