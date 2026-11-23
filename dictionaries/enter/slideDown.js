(t, p, ctx) => ({ y: -p.distance * ctx.height * (1 - t), opacity: p.fade ? Math.min(1, t * 2) : 1 })
