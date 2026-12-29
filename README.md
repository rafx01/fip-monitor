# FIP Monitor (prova de conceito)

Mostra métricas do PC e galerias de fotos e GIFs no Logitech/Saitek Flight Instrument Panel.

## Requisitos
- Driver do FIP instalado (Logitech DirectOutput).
- **MSI Afterburner aberto**: é dele que vêm temperatura, uso, clock, potência e fan de CPU e GPU.
  A RAM vem do Windows e o tamanho da VRAM vem do registro do driver de vídeo.

## Uso
Rode `dist\FipMonitor.exe`. A janela abre, e o programa continua rodando no ícone perto do relógio
mesmo depois que você fecha a janela.

- **Clique no ícone da bandeja** para abrir a janela (tema escuro). Ela mostra:
  - a **prévia ao vivo** do que está no painel;
  - os botões **S1–S6**, que funcionam como os do painel;
  - as **galerias de S4 e S5**. Em cada uma você dá um nome, adiciona fotos e GIFs (botão *Adicionar…*
    ou arrastando arquivos e pastas), ordena, escolhe o encaixe (preencher ou mostrar inteira) e define se
    a imagem troca sozinha;
  - a aba **S6 · Tocando agora**, com música, artista, player e os botões anterior, tocar/pausar e próxima.
- **No painel:**
  - **S1, S2 e S3** mostram as telas Geral, CPU e GPU.
  - **S4 e S5** abrem a galeria do botão. Apertar de novo passa para a próxima imagem.
  - **S6** mostra a capa do que está tocando: quadrada, centralizada, sem texto, com as laterais desfocadas
    na cor predominante da capa. Apertar de novo toca ou pausa.
  - **Knob esquerdo:** troca de tela (pula as galerias vazias e o S6 quando nada está tocando).
  - **Knob direito:** troca de imagem na galeria ou de faixa no S6; nas telas de métricas, troca de tela.
  - O LED do botão da tela atual fica aceso.

O S6 usa o controle de mídia do Windows, o mesmo que mostra a capa quando você aperta as teclas de
volume. Funciona com o app de desktop do Spotify e com outros players que aparecem ali, sem login.

Formatos: JPG, PNG, BMP e GIF animado. A rotação das fotos de celular (EXIF) é respeitada. GIFs com mais
de 300 quadros pulam quadros para economizar memória.

A configuração fica em `Documentos\FIP Monitor\config.xml`, e a versão anterior a cada salvamento
fica em `config.bak`. As galerias guardam o caminho dos arquivos, então não mova nem apague os originais.

## Restaurar o painel
Use **Restaurar painel ao padrão…** (na janela ou no menu do ícone) ou rode `FipMonitor.exe --restaurar`.
Isso:
1. apaga os LEDs e remove a página do FIP Monitor;
2. reinicia o serviço *Logitech DirectOutput* (pede permissão de administrador), o que limpa as páginas
   de qualquer programa e volta o FIP à tela padrão do driver;
3. fecha o FIP Monitor. As galerias continuam salvas.

## Iniciar com o Windows
Marque **Iniciar com o Windows** no canto inferior esquerdo da janela. O app cria uma entrada em
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, só para o seu usuário e sem precisar de administrador.
Ao entrar no Windows, ele abre só no ícone da bandeja. Se o serviço do FIP ainda estiver subindo, ele tenta
de novo por até 1 minuto. A entrada aparece também na aba *Aplicativos de inicialização* do Gerenciador de
Tarefas, e o checkbox mostra se ela foi desativada por lá. Se o `.exe` mudar de pasta, o caminho registrado é
atualizado na próxima vez que o app abrir.

## Outros comandos
- `FipMonitor.exe --minimizado`: inicia só no ícone da bandeja, sem abrir a janela.
- `FipMonitor.exe --preview <pasta>`: grava as telas de métricas em PNG sem usar o painel.
- `FipMonitor.exe --restaurar --sem-confirmar`: restaura sem perguntar antes (o Windows ainda pede a permissão de administrador).
- Abrir o `.exe` de novo com ele já rodando só traz a janela para a frente.
- Log: `Documentos\FIP Monitor\log.txt`.

Até a versão 0.3 a configuração ficava em `%LOCALAPPDATA%\FipMonitor`. Esse local era virtualizado pelo
Windows quando o app era aberto pelo Claude, e cada instância podia enxergar uma cópia diferente. Por isso
os dados passaram para Documentos. Na primeira execução, uma config antiga é migrada automaticamente.

## Compilar
```powershell
.\build.ps1
```
Usa o `csc.exe` do .NET Framework que já vem no Windows. Não precisa instalar nada.
Código em `src\`:
- `Core.cs`: SDK, sensores e log
- `Renderer.cs`: telas de métricas
- `Media.cs`: fotos e GIFs
- `FipApp.cs`: painel, botões e loop
- `Ui.cs`: janela e bandeja
- `Program.cs`: ponto de entrada e opções de linha de comando
