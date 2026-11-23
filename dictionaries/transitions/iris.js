(t, p) => ({ out: {}, in: { clip: t >= 1 ? null : `circle(${t * 150}% at ${p.x * 100}% ${p.y * 100}%)` } })
