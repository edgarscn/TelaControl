# TelaControl

Aplicativo leve, nativo e **universal** para Windows (WPF / .NET Framework 4.x) para controlar **quantas telas e monitores estiverem conectados** em qualquer computador (notebooks, desktops, setups multi-monitor ou multi-GPU), com detecção automática em tempo real.

## Por que é universal?

- **Qualquer quantidade de telas (1, 2, 3, 4, 6+ monitores)**: enumera automaticamente todos os monitores ativos via APIs nativas do Windows (`EnumDisplayMonitors`, `QueryDisplayConfig` e `EnumDisplaySettingsEx`) e adapta a interface com mapa visual proporcional e lista rolável.
- **Detecção automática de conexão/desconexão (Hot-Plug)**: escuta eventos `WM_DISPLAYCHANGE` e `SystemEvents.DisplaySettingsChanged` para reconhecer automaticamente monitores plugados ou removidos (HDMI, DisplayPort, USB-C, VGA, DVI, Miracast).
- **Identificação única por hardware (EDID)**: salva perfis independentes até mesmo para dois ou mais monitores idênticos do mesmo modelo no mesmo PC.
- **Suporte Multi-DPI (Per-Monitor DPI Aware v2)** e binário **AnyCPU** (funciona nativamente em Windows 64-bit e 32-bit, sem precisar instalar runtimes extras).
- **Motor híbrido de cor e brilho**:
  - **Temperatura de cor (2000K – 10000K)** via GPU Gamma Ramp (`SetDeviceGammaRamp`) com fallback automático de filtro estendido quando o limite ICM do Windows é atingido.
  - **Brilho físico de hardware**: WMI para telas integradas de notebooks (com correspondência por `InstanceName`) e **DDC/CI** (`dxva2.dll`) para brilho e contraste de monitores externos compatíveis.
  - **Brilho por software / Atenuação noturna (20% – 100%)**, **Gama (0.60 – 1.80)** e **Equilíbrio RGB (R/G/B)** — funciona em qualquer monitor, mesmo sem suporte a DDC/CI.

## Recursos

- Mapa visual interativo de todas as telas conectadas com seleção em 1 clique.
- Controle individual por tela **ou** modo **Sincronizar em todas as telas**.
- **6 perfis rápidos**: Padrão Dia (`6500K`), Leitura (`4800K`), Noite (`3400K`), Ultra Quente (`2600K`), Cinema (`5200K`) e Foco Frio (`7800K`).
- Controle de **resolução**, **taxa de atualização (Hz)** e **orientação (0° / 90° / 180° / 270°)** com **reversão automática de segurança em 15 segundos**.
- **Desligar e ligar telas (individual ou em conjunto)**:
  - **Desligar Esta Tela / Ligar Esta Tela**: corta o sinal de vídeo da tela selecionada no Windows (`SetDisplayConfig`), mantendo a tela visível no mapa e na lista com status *Desligada* para religar com 1 clique restaurando o layout original.
  - **Apagar (Tela Preta) / Apagar Todas**: escurece instantaneamente a(s) tela(s) com preto total e brilho mínimo mantendo todas as janelas no lugar (clique duplo ou `ESC` para acender).
  - **Standby DDC (`VCP 0xD6`)**: coloca monitores externos compatíveis em suspensão hardware via DDC/CI.
  - **Desligar Todas**: coloca todas as telas em suspensão real (`SC_MONITORPOWER`, mova o mouse ou aperte uma tecla para acordar) e **Ligar / Acender Todas** reativa qualquer tela desligada/apagada.
- Troca rápida de **modo de projeção** (*Estender*, *Duplicar*, *Só Tela 1*, *Só Tela 2*).
- Botão **Identificar Telas** que exibe o número e nome de cada monitor diretamente na tela física.
- Ícone na **Bandeja do Sistema** com menu rápido de perfis, restauração e submenu **Ligar / Desligar Telas**.
- Persistência automática de perfis por monitor em `%APPDATA%\TelaControl\settings.json`.

## Como compilar

Nenhuma dependência externa é necessária — o script usa o compilador C# (`csc.exe`) já presente no Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

O executável universal será gerado em `dist\TelaControl.exe`.

## Como executar os testes automatizados

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run_tests.ps1
```

Os testes validam detecção automática de telas, leitura de rampas GDI, matemática de temperatura de cor (Kelvin → RGB), clamping seguro para ICM do Windows, persistência de 6 monitores simultâneos (incluindo modelos idênticos) e inicialização da janela WPF.

## Estrutura do projeto

```text
TelaControl/
├── assets/
│   └── make_icon.ps1        # Gera o ícone nativo .ico da aplicação
├── src/
│   ├── Models.cs            # Modelos de monitores, perfis e configurações
│   ├── NativeDisplayApi.cs  # Declarações P/Invoke (user32, gdi32, dxva2, shcore, dwmapi)
│   ├── DisplayController.cs # Detecção universal, cor/gama, WMI/DDC-CI e resolução
│   ├── SettingsManager.cs   # Persistência JSON por ID de hardware EDID
│   ├── ThemeResources.cs    # Tema escuro moderno em WPF
│   ├── MainWindow.cs        # Interface principal e detecção hot-plug
│   ├── TrayManager.cs       # Bandeja do sistema e menu rápido
│   └── Program.cs           # Ponto de entrada (instância única + DPI Aware v2)
├── tests/
│   └── run_tests.ps1        # Suíte de testes automatizados
├── build.ps1                # Script de build AnyCPU sem dependências externas
└── LICENSE                  # Licença MIT
```
