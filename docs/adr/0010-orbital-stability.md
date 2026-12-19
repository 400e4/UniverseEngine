# ADR 0010 — Port the archived orbital stability audit as diagnostics

Status: Accepted for N1.4.

Reproduce G4.5.2's hierarchical orbital-node construction and G3.19.2
stability audit from the archived source, including source RNG stream and draw
order. Keep orbital values at the public SI and radian boundary. The audit is
read-only: it reports the source's invalid-orbit, radial-overlap, mutual-Hill,
compact-pair, resonance, satellite, ring, and binary-bound findings without
changing generated bodies, their order, or their formation checkpoint.

Keep formation's nine-mutual-Hill encounter resolution in its existing
N1.2b lifecycle stage. Do not treat the later audit's reject severity as a
generation instruction. N1.4 parity covers the five canonical orbital
architectures and G3.19.2 reports; long-term propagation and end-to-end
configuration parity remain separate work.
