(t, p) => ({ rotate: p.angle * (1 - t), scale: p.from + (1 - p.from) * t, opacity: p.fade ? Math.min(1, t * 1.5) : 1 })
