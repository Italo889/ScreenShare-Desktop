# ScreenShare Desktop

Aplicativo experimental para transmitir e assistir no Windows x64. Escolha uma janela, selecione a qualidade e compartilhe o link da sala com quem vai assistir. O aplicativo usa a captura de janela do OBS, H.264 e libwebrtc com uma ou três camadas. A sala usa o serviço ScreenShare no Cloudflare SFU.

[Baixar a beta pelo GitHub Releases](https://github.com/Italo889/ScreenShare-Desktop/releases)

[Histórico de mudanças e datas das versões](CHANGELOG.md)

## Antes de abrir

- Use Windows 10 ou 11 x64 com Direct3D 11. Em uma camada, o app tenta NVENC, AMD AMF ou Intel Quick Sync (QSV) na GPU usada pelo OBS. AMF em Radeon dedicada ou integrada e QSV em Intel ainda aguardam testes nos respectivos equipamentos. Em PCs modestos, comece com 720p30 e uma camada. Para áudio por aplicativo, prefira Windows 11.
- Baixe somente **ScreenShare.exe** e salve em uma pasta própria com permissão de gravação. O EXE inclui o .NET, os componentes de captura do OBS 32.1.2, o FFmpeg e as bibliotecas necessárias do Visual C++. Não é preciso instalar ou abrir o OBS.
- Ao abrir o programa, o .NET extrai arquivos temporários. Ao iniciar um teste, uma transmissão ou a reprodução, o aplicativo prepara as bibliotecas em `.local` ao lado do EXE. O modo por textura mantém nessa pasta uma cópia verificada do EXE por versão e os auxiliares de detecção do OBS. Essa pasta também guarda um identificador do dispositivo. Não a compartilhe.
- Na primeira abertura, o app tenta criar um atalho **ScreenShare P2P** no menu Iniciar do seu usuário. Mantenha o EXE na pasta escolhida. O atalho continua válido ao atualizar pelo app e pode ser excluído sem apagar o EXE. O programa não inicia junto com o Windows.
- A beta não tem assinatura Authenticode do Windows. Verifique a procedência do download. O mecanismo de atualização usa assinatura separada.

## Como o app escolhe a qualidade

O perfil inicial considera RAM, processadores lógicos e memória de vídeo dedicada do adaptador padrão. Em uma máquina de 8 GB com até 2 GB dedicados, o app sugere 720p30. Com 16 GB e vídeo integrado com pouca memória dedicada, sugere no máximo 720p60. São sugestões e todos os perfis continuam disponíveis. As camadas extras começam desativadas.

O modo de uma camada segue a ideia de manter as texturas no dispositivo gráfico, como no [caminho D3D11 do Sunshine](https://github.com/LizardByte/Sunshine/blob/master/src/platform/windows/display_vram.cpp). A implementação usa os módulos do próprio OBS. O motor verifica se o OBS ativou a saída por textura sem solicitar vídeo bruto, verifica o perfil H.264 e decodifica o primeiro quadro-chave antes de abrir a sala. O indicador **GPU** identifica esse caminho. Apenas o vídeo comprimido segue para o adaptador WebRTC. O áudio continua separado.

Quando a inicialização por textura falha ou há três qualidades, a compatibilidade usa quadros NV12 em memória, tenta NVENC e AMF pelo FFmpeg e depois x264 por CPU. O nome do codificador aparece durante o teste. Computadores sem codificador compatível podem precisar de 720p30 com uma camada. O uso de CPU depende da cena e da carga do jogo.

## Assistir no Windows

Selecione **Assistir**, digite os seis dígitos do convite ou cole o link completo e clique em **Entrar na sala**. Preserve os zeros à esquerda. O número aceita formatos como `001234` e `001 234`. O app também aceita o identificador original após o `#`, de 16 a 64 caracteres, com distinção entre maiúsculas e minúsculas. Os links devem ser HTTPS de `screensharep2p.netlify.app`.

Para usar o código de seis dígitos, os dois PCs precisam da beta 6 ou posterior. O número só funciona no app e deixa de valer se o transmissor reiniciar a transmissão. Se o número estiver indisponível, use o link completo. O vencimento do número não desconecta quem já está assistindo.

- Use o controle de volume ou o botão de som. Dê dois cliques no vídeo ou use **F11** para alternar a tela cheia. **Esc** sai da tela cheia. **Sair** desconecta apenas o espectador.
- A seleção de qualidade aparece quando a sala publica várias camadas no SFU. Em P2P ou com uma camada só, o player apresenta a qualidade original.
- **Modo leve** prefere a camada média quando disponível e limita a exibição local a 720p e 30 FPS. Se a fonte só enviar 1080p60, a recepção e a decodificação ainda trabalham com o vídeo original.
- O player usa libwebrtc e o áudio do Windows. Para H.264, o FFmpeg tenta D3D11VA no adaptador padrão do Windows, inclusive em vídeo integrado compatível. **H.264 GPU** indica decodificação em hardware. As texturas NV12 passam diretamente para a apresentação por Direct3D 11. Se o adaptador ou o perfil não for compatível ou a aceleração falhar, **H.264 CPU** indica a alternativa por software até a próxima conexão. A troca pode aguardar um quadro-chave. A apresentação ainda pode usar a GPU ou, se indisponível, o WPF. Não há WebView. A aba de transmissão fica indisponível enquanto você assiste.
- O teste de integração em `tests/watch.cjs` usa uma compilação de diagnóstico com `-p:LocalWatch=true` em `dist/player-test`, um servidor em `127.0.0.1` e um emissor sintético em Chrome. Requer Playwright indicado por `PW_LOCAL` e o módulo `ws`. O Chrome só é necessário para esse teste. A compilação comum exclui o comando de teste e os endereços locais.
- `node tests/watch.cjs H264 --hd --gpu` exige decodificação e apresentação em hardware sem leitura de volta pela CPU. Substitua `--gpu` por `--cpu` para forçar a decodificação por software ou por `--fallback` para simular sua ativação durante a reprodução. Adicione `--measure` para medir o uso de CPU do processo e os FPS durante oito segundos após o aquecimento.

## Transmitir

1. Abra o jogo em modo janela ou sem bordas. Evite minimizar a janela capturada.
2. Clique em **Atualizar lista** e escolha a janela exata. A opção de áudio inclui o aplicativo e seus subprocessos. O microfone fica fora da captura.
3. Comece com **Testar neste PC**. O teste de dez segundos usa a janela escolhida e não cria uma sala. Se o PC estiver sobrecarregado, reduza o perfil.
4. Clique em **Iniciar transmissão**. Use **Copiar link** ou, ao vivo, **Código da sala** para criar um convite de seis dígitos válido por até dez minutos. Clique no número para copiá-lo. O contador indica o tempo restante. Quem entrar pelo número recebe uma permissão de espectador para a transmissão atual, sem receber o link de 24 horas. Compartilhe convites só com pessoas de confiança. A transmissão usa a cota do serviço. Não há fallback P2P nesta beta.
5. **Parar** encerra a captura. A captura continua se o título mudar após a conexão à mesma janela. Fechar ou minimizar a janela encerra a captura. Se duas janelas tiverem o mesmo título, diferencie-as antes de começar. Em falhas transitórias de rede, o aplicativo tenta reabrir a mesma sala até três vezes, após 1, 2 e 4 segundos. O espectador pode precisar reabrir o link.

| Perfil | Teto do vídeo |
|---|---:|
| 720p30 | 3,2 Mbps |
| 720p60 | 6 Mbps |
| 1080p30 | 8 Mbps |
| 1080p60 | 11,5 Mbps |

Os limites da tabela são da camada principal. **Qualidade no navegador** habilita o envio simultâneo de mais duas resoluções para o seletor do site, com custo adicional de até 3,2 Mbps em 1080p ou 1,7 Mbps em 720p. Os perfis de 1080p oferecem 1080p, 720p e 360p. Os de 720p oferecem 720p, 480p e 240p. O teste local inclui as camadas selecionadas, sem medir a rede. A troca no site requer negociação de simulcast com o SFU.

**Copiar link** reserva o endereço da sala. O app o reutiliza por até 24 horas desde a criação, inclusive depois de reiniciar, na mesma pasta do EXE. **Novo link** troca o endereço das próximas transmissões. Expirar não interrompe uma transmissão em curso. O endereço fica em `.local/room.json`. Nos links novos, o serviço verifica a identidade local de quem transmite desde a primeira entrada. Nos antigos, a vinculação ocorre quando o transmissor entra após a atualização do servidor. Se mudar de PC ou perder a identidade local, use **Novo link**. Não compartilhe a pasta `.local`.

Reserve margem de upload para áudio, controle e retransmissões. Ao entrar o primeiro espectador, o teto inicial da camada principal em 1080p é de 6,4 Mbps por 1,8 s. Depois desse período, o teto sobe gradualmente conforme o perfil e a banda estimada. Os números da janela são do transmissor. O desempenho no jogo e no aparelho do espectador pode variar.

## Atualizar

Com a transmissão parada, clique em **Buscar atualizações**. A consulta acessa a API pública do GitHub deste projeto, incluindo pré-lançamentos. Ao confirmar uma versão superior, o aplicativo baixa o EXE e a assinatura, verifica versão e assinatura ECDSA P-256 com SHA-256, substitui o executável e reinicia. Mantém a versão anterior em `.bak`. Se precisar restaurá-la, feche o programa e copie o arquivo de backup para uma pasta separada com a extensão `.exe`. A pasta de preparação `.update-*` pode permanecer no disco.

## Compilar e testar

Use Windows x64, PowerShell 7, Visual Studio 2022 Build Tools com C++ e Windows SDK, e .NET SDK 10. O script baixa a distribuição [libwebrtc M146.7680.9.0](https://github.com/shiguredo-webrtc-build/webrtc-build/releases/tag/m146.7680.9.0) quando necessário e verifica o SHA-256 do ZIP. `Prepare-FFmpeg.ps1` verifica o ZIP do FFmpeg 7.1.1 e extrai apenas os cabeçalhos para `.work` na compilação. O EXE usa as DLLs que já acompanham o OBS. Para usar um SDK já extraído, defina `WEBRTC_ROOT` para a pasta com `include` e `lib`.

O script também verifica o SHA-256 da distribuição oficial do OBS e dos avisos das dependências, e usa as bibliotecas redistribuíveis x64 do Visual Studio 2022. Para aproveitar um ZIP local do OBS 32.1.2, defina `OBS_ZIP` com o caminho completo.

```powershell
./Build.ps1
./dist/ScreenShare.exe --test-color
./tests/Standalone.ps1
```

Para comparar os dois caminhos em 1080p60 com cor sólida, rode separadamente `./tests/Measure.ps1` e `./tests/Measure.ps1 -Compatibility`. Use `-Mode 0` para 720p30. O script mede o tempo de CPU do processo do motor durante 6,5 segundos e uma amostra de memória privada. O diagnóstico usa a saída local do codificador. Não estima o impacto de um jogo nem a qualidade de recepção. A compilação com `dotnet build` sem empacotar usa o modo de compatibilidade. Use o EXE de arquivo único para testar a GPU.

Para testar os perfis iniciais, execute `dotnet run --project tests/Check.csproj -- --profiles`. Para testar expiração e troca de link sem rede, execute `dotnet run --project tests/Check.csproj -- --links`. Para testar a codificação local em três camadas, use `./dist/ScreenShare.exe --test-color 0 --layers` ou acrescente `--cpu` para forçar x264.

O primeiro teste usa uma cor sólida. O segundo coloca apenas o EXE em uma pasta nova dentro de `.work`, captura a janela do próprio programa com `--exercise` e confere os caminhos das bibliotecas carregadas. Ambos são locais. O parâmetro de diagnóstico `--test-sfu-color` cria uma sala real por cerca de dez segundos. Use apenas com autorização do serviço.

A publicação usa o padrão `v0.1.0-beta.4` com versões de arquivo e assembly `0.1.0.4`. Para a próxima beta, incremente a revisão nos três campos do projeto. O mantenedor usa `Sign.ps1` com sua chave privada local protegida pelo Windows. A chave privada não faz parte do repositório. Um fork deve escolher a própria chave pública e o próprio repositório em `Updates.cs` antes de distribuir.

Para validar os artefatos oficiais localmente, execute `dotnet run --project tests/Check.csproj -- dist/ScreenShare.exe v0.1.0-beta.4` com o EXE e o arquivo .sig lado a lado. O teste cobre assinatura, arquivo adulterado, versão divergente e formato de tag.

## Licenças

Código do aplicativo desktop sob [GPLv3](LICENSE). Consulte os [componentes incluídos, código correspondente e instruções de compilação](COMPONENTS.md). Veja também os avisos de [WebRTC](WEBRTC-NOTICE.txt), [.NET](DOTNET-LICENSE.txt) e [componentes de terceiros](DOTNET-NOTICES.txt). O serviço, o site e o Worker não integram este repositório.
