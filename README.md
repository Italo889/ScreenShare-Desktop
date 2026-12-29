# ScreenShare Desktop

Transmissor experimental para Windows x64. Escolha uma janela, selecione a qualidade e compartilhe o link da sala com quem vai assistir. O aplicativo usa a captura de janela do OBS, NVENC H.264 e libwebrtc com uma camada. A sala usa o serviço ScreenShare no Cloudflare SFU.

[Baixar a beta pelo GitHub Releases](https://github.com/Italo889/ScreenShare-Desktop/releases)

## Antes de abrir

- Use Windows 10 ou 11 x64, GPU NVIDIA com NVENC H.264 e driver compatível. Para áudio por aplicativo, prefira Windows 11.
- Baixe somente **ScreenShare.exe** e salve em uma pasta própria com permissão de gravação. O EXE inclui o .NET, os componentes de captura do OBS 32.1.2, o FFmpeg e as bibliotecas necessárias do Visual C++. Não é preciso instalar ou abrir o OBS.
- Ao abrir o programa, o .NET extrai arquivos temporários. Ao iniciar um teste ou transmissão, o aplicativo prepara as bibliotecas em `.local` ao lado do EXE. Essa pasta também guarda um identificador do dispositivo. Não a compartilhe.
- A beta não tem assinatura Authenticode do Windows. Verifique a procedência do download. O mecanismo de atualização usa assinatura separada.

## Transmitir

1. Abra o jogo em modo janela ou sem bordas. Evite minimizar a janela capturada.
2. Clique em **Atualizar lista** e escolha a janela exata. A opção de áudio inclui o aplicativo e seus subprocessos. O microfone fica fora da captura.
3. Comece com **Testar neste PC**. O teste de dez segundos usa a janela escolhida e não cria uma sala. Se o PC estiver sobrecarregado, reduza o perfil.
4. Clique em **Iniciar transmissão**. Quando aparecer **Ao vivo**, use **Copiar link para assistir**. Qualquer pessoa com o link poderá assistir. A transmissão usa a cota do serviço. Não há fallback P2P nesta beta.
5. **Parar** encerra a captura. A captura também é encerrada se a janela mudar de título ou fechar. Em falhas transitórias de rede, o aplicativo tenta reabrir a mesma sala até três vezes, após 1, 2 e 4 segundos. O espectador pode precisar reabrir o link.

| Perfil | Teto do vídeo |
|---|---:|
| 720p30 | 3,2 Mbps |
| 720p60 | 6 Mbps |
| 1080p30 | 8 Mbps |
| 1080p60 | 11,5 Mbps |

Reserve margem de upload para áudio, controle e retransmissões. Ao entrar o primeiro espectador, o vídeo começa com até 5,2 Mbps por cerca de 15 segundos. O teto sobe gradualmente conforme o perfil e a banda estimada. Os números da janela são do transmissor. O desempenho no jogo e no aparelho do espectador pode variar.

## Atualizar

Com a transmissão parada, clique em **Buscar atualizações**. A consulta acessa a API pública do GitHub deste projeto, incluindo pré-lançamentos. Ao confirmar uma versão superior, o aplicativo baixa o EXE e a assinatura, verifica versão e assinatura ECDSA P-256 com SHA-256, substitui o executável e reinicia. Mantém a versão anterior em `.bak`. Se precisar restaurá-la, feche o programa e copie o arquivo de backup para uma pasta separada com a extensão `.exe`. A pasta de preparação `.update-*` pode permanecer no disco.

## Compilar e testar

Use Windows x64, PowerShell 7, Visual Studio 2022 Build Tools com C++ e Windows SDK, e .NET SDK 10. O script baixa a distribuição [libwebrtc M146.7680.9.0](https://github.com/shiguredo-webrtc-build/webrtc-build/releases/tag/m146.7680.9.0) quando necessário e verifica o SHA-256 do ZIP. Para usar um SDK já extraído, defina `WEBRTC_ROOT` para a pasta com `include` e `lib`.

O script também verifica o SHA-256 da distribuição oficial do OBS e dos avisos das dependências, e usa as bibliotecas redistribuíveis x64 do Visual Studio 2022. Para aproveitar um ZIP local do OBS 32.1.2, defina `OBS_ZIP` com o caminho completo.

```powershell
./Build.ps1
./dist/ScreenShare.exe --test-color
./tests/Standalone.ps1
```

O primeiro teste usa uma cor sólida. O segundo coloca apenas o EXE em uma pasta nova dentro de `.work`, captura a janela do próprio programa com `--exercise` e confere os caminhos das bibliotecas carregadas. Ambos são locais. O parâmetro de diagnóstico `--test-sfu-color` cria uma sala real por cerca de dez segundos. Use apenas com autorização do serviço.

A publicação usa o padrão `v0.1.0-beta.2` com versões de arquivo e assembly `0.1.0.2`. Para a próxima beta, incremente a revisão nos três campos do projeto. O mantenedor usa `Sign.ps1` com sua chave privada local protegida pelo Windows. A chave privada não faz parte do repositório. Um fork deve escolher a própria chave pública e o próprio repositório em `Updates.cs` antes de distribuir.

Para validar os artefatos oficiais localmente, execute `dotnet run --project tests/Check.csproj -- dist/ScreenShare.exe v0.1.0-beta.2` com o EXE e o arquivo .sig lado a lado. O teste cobre assinatura, arquivo adulterado, versão divergente e formato de tag.

## Licenças

Código do transmissor sob [GPLv3](LICENSE). Consulte os [componentes incluídos, código correspondente e instruções de compilação](COMPONENTS.md). Veja também os avisos de [WebRTC](WEBRTC-NOTICE.txt), [.NET](DOTNET-LICENSE.txt) e [componentes de terceiros](DOTNET-NOTICES.txt). O serviço, o site e o Worker não integram este repositório.
