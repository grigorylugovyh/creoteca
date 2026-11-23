(t, p, ctx) => ({ blur: p.amount * ctx.width / 100 * (1 - t), opacity: p.fade ? Math.min(1, t * 1.5) : 1 })
