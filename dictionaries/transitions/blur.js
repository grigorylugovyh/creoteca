(t, p, ctx) => ({ out: { opacity: 1 - t, blur: p.amount * ctx.width / 100 * t }, in: { opacity: t, blur: p.amount * ctx.width / 100 * (1 - t) } })
