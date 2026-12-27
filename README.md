<p align="center">
  <img src="PeStalUI/Assets/PeStal.png" width="120" alt="Ícone do PeStal"/>
</p>

<h1 align="center">PeStal — Guitar Rig</h1>

<p align="center">
  <b>Rig de guitarra para Windows</b> com capturas NAM, respostas de impulso (IR), pedais e amplificadores em paralelo — tudo num só ecrã.
</p>

<p align="center">
  <a href="https://gitlab.com/pedrosousa-dev13/pessoal/pestal/-/releases/v0.6.0"><b>Descarregar o instalador estável (v0.6.0)</b></a>
</p>

> A **v0.7.0** é uma pré-visualização de código da nova interface. Ainda não inclui instalador Windows: até à validação em Windows, usa o instalador estável **v0.6.0**.

## PeStal Studio · Pré-visualização

![Studio: amplificador BE100, seis controlos e cadeia de sinal com os pedais ativos](docs/screenshots/studio.png)

O Studio já cobre as páginas da aplicação Windows: **Amp**, **Cabinet**, **Effects**, **Tuner**, **Routing**, **Library**, **Presets**, **Audio**, **MIDI** e **Help**, com cinco snapshots. Arrasta um `.nam` para um pedal: o Studio deteta Distortion, Fuzz, Overdrive, Reverb e as restantes famílias pelos metadados ou pelo nome. A aparência pode ser corrigida no seletor **Appearance**; a captura mantém sempre o processador e os parâmetros reais do NAM.

![Captura NAM identificada como distorção, com o nome do ficheiro e o seletor de aparência](docs/screenshots/studio-nam.png)

![Cabinet com dois microfones: posição no cone, distância relativa e ângulo](docs/screenshots/studio-cab.png)

Para experimentar, descarrega ou clona o repositório, mantém a estrutura das pastas e abre [`docs/studio.html`](docs/studio.html) no navegador. **Esta demonstração não processa áudio, não liga a um dispositivo MIDI e não faz parte de qualquer instalador. O instalador estável continua a ser o da v0.6.0.**

## Aplicação para Windows

![Página do amplificador na aplicação PeStal para Windows](docs/screenshots/amp.png)

## Sobre

O **PeStal** é uma aplicação desktop independente para Windows 10/11 (x64), feita em Avalonia e .NET 10, que corre o motor de áudio [Stompbox](https://github.com/mikeoliphant/Stompbox) em processo. Não precisas de DAW nem de plugins: abres a app, carregas uma captura NAM e uma cabinet IR, escolhes o driver de áudio e tocas.

## O que podes fazer

- **Cadeia de sinal visual** — o dock no fundo mostra o percurso `IN → amps → pedais → OUT`. Arrasta os blocos para reordenar, clica para abrir a página respetiva e liga o **Analyzer** para ver o espectro. Os níveis de entrada e saída têm sliders próprios no `IN` e no `OUT`.
- **Amplificadores em paralelo** — até 4 amps (A–D) em paralelo, cada um com o seu ganho, captura, IR e nível. Usa **Add amp** / **Expand to 3** e escolhe o amp ativo no seletor por cima do painel. Um amp sem captura carregada fica silenciado: não deixa passar nem amplifica sinal limpo.
- **Controlos de amp a sério** — `Gain`, `Bass`, `Middle`, `Treble`, `Presence` e `Master` em seis knobs físicos. Os cortes e reforços desenham o arco a partir das 12 horas (duplo clique repõe o valor).
- **Capturas NAM** — importa `.nam`, `.json` ou `.aidax`, ou arrasta ficheiros para a janela. Arquivos `.zip` com várias capturas abrem um seletor para escolheres a que queres carregar. A biblioteca de capturas fica disponível em **Browse models**.
- **Cabinet e microfones** — carrega IRs `.wav` (também por drag & drop), escolhe a resposta de cabinet e usa o **MicSim** com dois microfones: posição, ângulo, distância, mistura e fase.
- **Pedais** — biblioteca sempre visível na página **Effects**, organizada em Dynamics, Drive, Mod, Time, EQ, Gates e Captures. Cada pedal expõe os controlos reais do motor, com unidades a sério (ms, Hz, dB, %): Drive, Fuzz, Delay (com modulação, wow e flutter), Reverb/Plate/Spring/Shimmer/ConvoReverb (pre-delay, decay, tone, low/high cut), Chorus, Flanger, Phaser, Tremolo, Compressor (makeup gain), PitchShift, Octave, EQ-7, BEQ-7, Wah, AutoWah, Boost, gates… Podes pôr pedais antes dos amps, em cada lane ou na saída partilhada.
- **Presets e snapshots** — o menu mostra apenas os presets que guardaste (guardar, guardar como, duplicar, renomear, apagar); a pesquisa e as setas percorrem só esses. Tens ainda 5 slots de snapshots com pré-visualização e **Save & Play**.
- **Afinador, MIDI e áudio** — página **Tuner** com afinador cromático e 13 afinações de seis cordas (E Standard, Drop D, Eb Standard, Drop C#, D Standard, Drop C, Drop B, Drop A, Open G, Open D, DADGAD…), notas das seis cordas e indicação para subir/descer — ouves a guitarra enquanto afinas. Mapeamento de CC MIDI e configuração de áudio com driver (ASIO, WASAPI, JACK ou relógio interno), dispositivo, sample rate, buffer, modo de entrada (`Input 1` / `Mix 1+2`), oversampling 1×/2×/4× e trim de entrada.

![Reverb com os novos controlos: Size, Decay, Mix, Tone, Pre-Delay, Low Cut e High Cut](docs/screenshots/reverb.png)

![Dois amplificadores em paralelo com pedais antes e depois](docs/screenshots/parallel.png)

## Instalação

1. Abre a **[release estável v0.6.0](https://gitlab.com/pedrosousa-dev13/pessoal/pestal/-/releases/v0.6.0)** e descarrega `PeStal-Setup.exe`. A v0.7.0 é apenas uma pré-visualização de código e não traz instalador.
2. Executa o instalador. A instalação é por utilizador (fica em `%LOCALAPPDATA%\PeStal`), cria atalhos no Ambiente de Trabalho e no Menu Iniciar e não precisa de permissões de administrador.
3. O instalador não é assinado, por isso o Windows pode mostrar o aviso do SmartScreen na primeira vez: escolhe **Mais informações** → **Executar mesmo assim**.

Também podes descarregar o `PeStal.msi` diretamente na mesma release.

## Primeiros passos

1. Abre o PeStal e vai a **Audio** para escolher o driver, o dispositivo, o sample rate e o buffer (o PeStal arranca com o relógio interno se não houver dispositivo).
2. Em **AMP**, carrega uma captura NAM em **Browse models** (ou arrasta um `.nam` / `.zip` para a janela).
3. Em **CABINET**, carrega um `.wav` de resposta de impulso e ajusta os microfones.
4. Em **EFFECTS**, escolhe o destino e adiciona pedais da biblioteca; no dock podes arrastá-los para mudar a ordem.
5. Guarda o teu som com **Save** (ou **Save as…**) e usa os **Snapshots** para guardar variações rápidas.

## Compilar a partir do código

Pré-requisitos: Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download), CMake + Visual Studio 2022 com a carga de trabalho **Desktop development with C++**, e Python 3 (testes e instalador).

```powershell
# 1. Motor nativo (stompbox-capi.dll)
cmake -S Stompbox -B Stompbox/build
cmake --build Stompbox/build --config Release --parallel

# 2. Aplicação
dotnet build PeStalUI/PeStalUI.csproj -c Release
dotnet run --project PeStalUI/PeStalUI.csproj -c Release
```

O `StompboxAPI.csproj` copia automaticamente `Stompbox/build/stompbox-capi/Release/stompbox-capi.dll` para junto do `PeStal.exe`.

Para gerar o instalador completo (`PeStal.msi` + `PeStal-Setup.exe`, com testes, publish self-contained e WiX v4):

```powershell
python PeStalUI/Installer/release.py
```

## Testes

```powershell
python -m unittest discover -s PeStalUI/Tests
```

Os testes de `PeStalUI/Tests` verificam os contratos da interface (layout, rotas, presets, parâmetros). O harness nativo em `Spikes/InterfaceTests` corre o motor real sem hardware de áudio e é executado pelo `release.py`.

## Estrutura do repositório

```
PeStalUI/            aplicação Avalonia (.NET 10)
  Assets/            ícone, arte e os presets de fábrica (embutidos)
  Controls/          knobs, faceplates, painel de routing, espectro
  Services/          motor (EngineService), áudio, presets, snapshots, importação
  ViewModels/ Views/ ecrãs e lógica de apresentação
  Tests/             testes de contrato da interface
  Installer/         fontes WiX (PeStal.wxs, Setup.wxs) e release.py
Stompbox/            fork do motor Stompbox (C++ + StompboxAPI em C#)
Spikes/              harness de integração e testes das várias fases
docs/screenshots/    imagens usadas neste README
```

## Créditos e licença

- **Stompbox** — motor de guitarra de [Mike Oliphant](https://github.com/mikeoliphant/Stompbox), licenciado em GPL-3.0. Este repositório inclui um fork com alterações próprias: amplificadores em paralelo (cadeias `Split`/`Branch`), plugin `AmpTone` (Bass/Middle/Treble/Presence), `MicSim`, host `VstHost`, remoção do limite de 2048 amostras nas IRs de cabinet, entre outras.
- **NeuralAudio** — capturas NAM, licença MIT. Avisos de terceiros em `Stompbox/THIRD-PARTY-NOTICES.txt` e `Stompbox/Dependencies/NeuralAudio/THIRD-PARTY-NOTICES.txt`.
- **Avalonia**, **AudioIOSharp** e restantes dependências mantêm as suas próprias licenças.

O PeStal é distribuído sob **GPL-3.0** (ver [`LICENSE`](LICENSE)), por incorporar o motor Stompbox.

---

Feito por **Pedro Sousa**.
