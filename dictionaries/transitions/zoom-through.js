(t, p, ctx) => ({ out: { scale: 1 + (p.scale - 1) * t, blur: ctx.width / 108 * t, opacity: 1 - t }, in: { scale: 0.9 + 0.1 * t, opacity: t } })
