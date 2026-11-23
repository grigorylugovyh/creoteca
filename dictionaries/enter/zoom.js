(t, p) => ({ scale: p.from + (1 - p.from) * t, opacity: p.fade ? Math.min(1, t * 2) : 1 })
