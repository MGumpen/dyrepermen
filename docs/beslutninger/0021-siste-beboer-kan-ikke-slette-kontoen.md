# 0021 — Siste beboer kan ikke slette kontoen mens gjestene er igjen

**Status:** Vedtatt
**Dato:** 2027-01-01
**Gjelder:** plan kapittel 12.3 og 12.5 — forlate husstand og slette konto

## Kontekst

Planen sier at siste medlem må velge: slette husstanden, eller legge til noen først.
Den ble skrevet før gjesterollen (ADR 0009), da alle medlemmer var likestilte.

Kontoslettingen telte derfor bare medlemmer. Hadde husstanden én beboer og én gjest,
var beboeren ikke «siste medlem», og kontoen ble slettet uten spørsmål. Igjen sto en
husstand med bare gjester. De kan verken endre innstillinger, legge til medlemmer
eller slette husstanden, så den var låst for alltid. `FjernMedlem` og `EndreRolle`
hadde allerede regelen om minst én beboer.

## Beslutning

Er brukeren eneste beboer i en husstand som har gjester, stoppes slettingen.
Kontosiden sier hvilken husstand det gjelder, og viser ikke skjemaet. Regelen
håndheves i `KontoService.SlettBruker`.

Brukeren har to veier videre, begge på innstillingssiden:

- legge til en beboer til, og så slette kontoen
- fjerne gjestene. Da er brukeren eneste medlem, og den vanlige slettingen av konto og
  husstand gjelder

## Alternativer som ble valgt bort

- **Gjøre en gjest til beboer automatisk.** Det gir noen rettigheter ingen har
  bestemt at de skal ha.
- **Slette husstanden med gjestene i.** Det kan ikke angres, og gjestene mister
  tilgangen uten varsel.

## Konsekvens

Den som vil slette kontoen, må noen ganger gjøre ett steg først. Det steget krever
aldri noen andre: det er nok å fjerne gjestene.
