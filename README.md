<p align="center">
  <img src="src/LogBlade.Front/Assets/LogBlade.png" alt="LogBlade icon" width="96" height="96">
</p>

<h1 align="center">LogBlade</h1>

<p align="center">
  A fast, portable Windows log viewer built directly on Win32.<br>
  Um visualizador de logs rápido e portátil para Windows, construído diretamente sobre Win32.
</p>

<p align="center">
  <a href="https://github.com/IanCastro/LogBlade/releases">Download</a> ·
  <a href="https://github.com/IanCastro/LogBlade/issues">Report an issue</a> ·
  <a href="#português">Português</a>
</p>

![LogBlade displaying a structured log file](docs/images/logblade-main.png)

## English

LogBlade opens large text logs without building a global line index before showing the first viewport. The application is a native Windows desktop executable with no web view, installer, telemetry, or required .NET installation.

### Highlights

- Progressive, viewport-first loading for large files.
- Multi-stage text or regular-expression filtering with keyboard navigation and manual reordering.
- Configurable display parsers with automatic selection by file name Regex.
- Custom highlighting rules with foreground, background, bold, and italic styles.
- Live updates when an open file grows.
- Open files from the UI, command line, or Explorer drag-and-drop, or paste text from the clipboard.
- Built-in dark, light and Windows high-contrast themes, plus editable custom palettes.
- Import and export parser and highlighting configurations.
- Portable NativeAOT executable for Windows x64.

### Install and run

1. Open the [Releases page](https://github.com/IanCastro/LogBlade/releases).
2. Download `LogBlade-<version>-win-x64.zip` and optionally verify it with `SHA256SUMS.txt`.
3. Extract the ZIP to a folder of your choice.
4. Run `LogBlade.exe`, then choose **Open...**, or pass a file on the command line:

```powershell
.\LogBlade.exe C:\logs\application.log
```

To open several windows together, use `.\LogBlade.exe --session A.log "B with spaces.log"`. You can list the same file twice for independent views. Press `Ctrl+Shift+W` to close all windows, then start LogBlade without arguments to restore them, including their Filters and Detached windows. Each close replaces what the next start restores, so closing windows one at a time restores only the last one.

LogBlade supports Windows 10 and Windows 11 on x64 processors. Release builds are self-contained and do not require a separate .NET runtime.

Parser and highlighting configurations are stored in the `.local` folder beside `LogBlade.exe`. If Beta 1 created this folder beside a log opened through **Open with**, close LogBlade and manually copy `parser-rules.json` and `highlighting-rules.json` into `<LogBlade folder>\.local`.

On first start, LogBlade also creates `.local\app-settings.json`. `RegexNonBacktrackingMaxAutomataSize` controls the structural size accepted by the non-backtracking Regex engine and defaults to `10000`; it accepts any positive integer, but larger values can increase compilation time and memory use. `Theme` selects `.local\<Theme>.lbt` and defaults to `dark-theme`; existing settings receive that property automatically without changing the Regex limit.

The built-in palettes are created as `.local\dark-theme.lbt`, `.local\light-theme.lbt` and `.local\high-contrast-theme.lbt`. Use the palette button in the top bar to switch immediately between **Dark**, **Light** and **High contrast** in the current LogBlade window and all of its open auxiliary windows. Theme colors accept fixed `#RRGGBB` values or Windows colors such as `System:Window`, while `NativeMode` accepts `Dark`, `Light` or `System`. High contrast follows the Windows contrast theme when enabled; otherwise, LogBlade uses a built-in black palette with white text, yellow selection and cyan links. Windows changes take effect without restarting or changing the saved theme. Valid theme files are not rewritten automatically. An invalid built-in theme displays a warning, is preserved in a timestamped backup and is replaced with its complete default palette; the current run uses the built-in dark theme when the error is first found.

Saved custom themes appear below the presets in the palette menu. In **Configure themes...**, **Duplicate** adds an unsaved copy to the editor list. Change its name or colors, then use **Save** to keep it. Closing the editor keeps the last valid saved theme selected, including after restarting LogBlade. Duplicating **High contrast** copies the colors currently shown as fixed values.

> [!WARNING]
> The `0.1.0` beta is not digitally signed. Windows SmartScreen may display an “unrecognized app” warning. Only run a binary downloaded from this repository and verify its SHA-256 checksum before bypassing the warning.

### Supported text encodings

- UTF-8 with BOM
- UTF-16 LE with BOM
- UTF-16 BE with BOM
- Windows-1252 when no BOM is present

Application logs are stored under `%LOCALAPPDATA%\LogBlade\logs`, with `%TEMP%\LogBlade\logs` as a fallback. LogBlade processes files locally and does not send telemetry.

### Build from source

Requirements: Windows x64 and the .NET 10 SDK with the NativeAOT build prerequisites. `.\setup.ps1` installs what is missing after asking, and `.\setup.ps1 -Check` only shows it.

```powershell
.\test-back.ps1
.\test-front.ps1
.\package.ps1 -Version 0.1.0-beta.4 -RequireNativeAot
.\release.ps1 -Version 0.1.0-beta.4 -RequireNativeAot
```

The final ZIP and checksum file are written to `artifacts\release`.

The front-end tests open their windows on a hidden desktop, so you can keep using the computer. Use `.\test-front.ps1 -Visible` to see them.

## Português

O LogBlade abre logs de texto grandes sem precisar criar um índice global de linhas antes de mostrar a primeira tela. O aplicativo é um executável desktop nativo para Windows, sem web view, instalador, telemetria ou instalação separada do .NET.

### Principais recursos

- Carregamento progressivo que prioriza a área visível em arquivos grandes.
- Filtros de texto ou expressão regular em múltiplas etapas, com navegação por teclado e reordenação manual.
- Parsers configuráveis com seleção automática por Regex do nome do arquivo.
- Regras de destaque com cores, negrito e itálico.
- Atualização ao vivo quando o arquivo aberto cresce.
- Abertura pela interface, linha de comando ou arrastar e soltar do Explorer, além de texto da área de transferência.
- Temas escuro, claro e alto contraste do Windows, além de paletas personalizadas editáveis.
- Importação e exportação de configurações de parser e destaque.
- Executável NativeAOT portátil para Windows x64.

### Instalação e uso

1. Abra a [página de Releases](https://github.com/IanCastro/LogBlade/releases).
2. Baixe `LogBlade-<versão>-win-x64.zip` e, opcionalmente, confira o arquivo `SHA256SUMS.txt`.
3. Extraia o ZIP para qualquer pasta.
4. Execute `LogBlade.exe` e selecione **Open...**, ou passe o arquivo pela linha de comando:

```powershell
.\LogBlade.exe C:\logs\aplicacao.log
```

Para abrir várias janelas juntas, use `.\LogBlade.exe --session A.log "B com espaços.log"`. Você pode repetir o mesmo arquivo para ter duas visualizações independentes. Pressione `Ctrl+Shift+W` para fechar todas as janelas e inicie o LogBlade sem argumentos para restaurá-las, incluindo os Filters e as Detached. Cada fechamento substitui o que será restaurado. Por isso, ao fechar as janelas uma a uma, somente a última é restaurada.

O LogBlade suporta Windows 10 e Windows 11 em processadores x64. As releases são autocontidas e não exigem uma instalação separada do .NET.

As configurações de parser e destaque ficam na pasta `.local` ao lado de `LogBlade.exe`. Se a Beta 1 criou essa pasta junto de um log aberto por **Abrir com**, feche o LogBlade e copie manualmente `parser-rules.json` e `highlighting-rules.json` para `<pasta do LogBlade>\.local`.

Na primeira inicialização, o LogBlade também cria `.local\app-settings.json`. `RegexNonBacktrackingMaxAutomataSize` controla o tamanho estrutural aceito pelo mecanismo Regex sem backtracking e usa `10000` por padrão; ele aceita qualquer inteiro positivo, mas valores maiores podem aumentar o tempo de compilação e o uso de memória. `Theme` seleciona `.local\<Theme>.lbt` e usa `dark-theme` por padrão; configurações existentes recebem essa propriedade automaticamente sem alterar o limite Regex.

As paletas embutidas são criadas em `.local\dark-theme.lbt`, `.local\light-theme.lbt` e `.local\high-contrast-theme.lbt`. Use o botão de paleta na barra superior para alternar imediatamente entre **Dark**, **Light** e **High contrast** na janela atual do LogBlade e em todas as janelas auxiliares abertas. As cores aceitam valores fixos `#RRGGBB` ou cores do Windows, como `System:Window`, enquanto `NativeMode` aceita `Dark`, `Light` ou `System`. O High contrast segue o tema de contraste do Windows quando ativo; caso contrário, o LogBlade usa uma paleta embutida com fundo preto, texto branco, seleção amarela e links ciano. Mudanças no Windows são aplicadas sem reiniciar nem alterar o tema salvo. Arquivos de tema válidos não são regravados automaticamente. Um tema embutido inválido mostra um aviso, é preservado em um backup com timestamp e é substituído pela paleta padrão completa; na primeira execução que encontra o erro, o aplicativo usa o tema escuro embutido.

Temas personalizados salvos aparecem abaixo dos padrões no menu da paleta. Em **Configure themes...**, **Duplicate** adiciona uma cópia não salva à lista do editor. Altere o nome ou as cores e use **Save** para manter a cópia. Fechar o editor mantém o último tema válido e salvo selecionado, inclusive após reiniciar o LogBlade. Duplicar **High contrast** copia as cores exibidas como valores fixos.

> [!WARNING]
> A beta `0.1.0` ainda não possui assinatura digital. O Windows SmartScreen pode mostrar um aviso de “aplicativo não reconhecido”. Execute somente o binário baixado deste repositório e confira o SHA-256 antes de ignorar o aviso.

Os logs do próprio aplicativo ficam em `%LOCALAPPDATA%\LogBlade\logs`, com fallback para `%TEMP%\LogBlade\logs`. Todo o processamento ocorre localmente e nenhuma telemetria é enviada.

## License

LogBlade is available under the [MIT License](LICENSE).
