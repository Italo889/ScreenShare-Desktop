# Comparativo local de desempenho

Os ensaios sintéticos são independentes da medição com jogo. Nenhum script é chamado ao abrir o aplicativo ou gerar uma versão.

## Comparar os dois caminhos sem abrir uma sala

Na raiz do desktop, com as dependências do projeto já preparadas, use pastas exclusivas para os binários de laboratório. O argumento numérico do Python identifica uma série nova e evita sobrescrever resultados anteriores.

```powershell
.\native\build.cmd
dotnet publish ScreenShare.csproj -c Release -p:LayerBench=true -o dist/lab-motion
python -B tests/compare_layers.py 1 --modes 3 1 2 0 --rounds 3
```

Os modos 0, 1, 2 e 3 representam 720p30, 720p60, 1080p30 e 1080p60. A cena sintética se desloca no OBS. Cada execução dura cerca de 10 s após a inicialização. As médias de FPS, CPU e bitrate descartam os dois primeiros segundos. Os JSONs em `.work/lab-trio/<série>` registram o motor e, quando disponível, a placa inteira indicada pelo índice 0 da NVML. Confirme a placa em sistemas híbridos. Compare medianas por perfil e mantenha os registros individuais. O bitrate das camadas é agregado e anterior ao transporte.

## Verificar a negociação WebRTC

```powershell
.\native\build.cmd loop
dotnet publish ScreenShare.csproj -c Release -p:LayerBench=true -p:LayerLoop=true -o dist/lab-loop
Start-Process .\dist\lab-loop\ScreenShare.exe -WorkingDirectory (Resolve-Path dist/lab-loop) -ArgumentList '--test-color 1 --motion --layers --gpu-layers' -WindowStyle Hidden -Wait -RedirectStandardError .work/loop.err -RedirectStandardOutput .work/loop.log
```

Verifique os contadores crescentes de quadros e bytes de saída dos RIDs a, b e c, inclusive em 720p. Repita com `--compat` no lugar de `--gpu-layers`. A resposta SDP do par local simula a aceitação das três camadas. O receptor de teste compartilha uma faixa e não é um SFU. A contagem decodificada não mede a fluidez de um espectador. Os binários com LayerLoop ou LayerBench são exclusivos dos testes e não devem ser distribuídos.

## Limite de 8 Mbps no processo de laboratório

Use o transporte de laboratório gerado por `native\build.cmd loop` e a compilação com LayerLoop e LayerBench habilitados. No PowerShell 7.4 ou posterior, execute a partir da raiz do desktop.

```powershell
dotnet publish ScreenShare.csproj -c Release -p:LayerBench=true -p:LayerLoop=true -o dist/lab-uplink
./tests/Uplink.ps1 -Name teste1
```

O teste redireciona apenas os dois pares locais do processo para uma fila UDP que aceita os dois endereços negociados. A oferta não fornece ao receptor um caminho direto para o transmissor. A ponte limita apenas a subida, com 1.000 bytes por milissegundo incluindo IPv4 e UDP, tolerância de rajada de 20 ms e fila máxima de 100 ms. O sentido de volta continua livre. A fila é descartada ao sair do processo. O ensaio não modifica rotas, QoS, firewall ou outras aplicações.

Por padrão, são 26 s de preparação, 120 s com limite e 25 s após a liberação. Os contadores de cada camada vêm da saída RTP do transmissor. A coluna wire soma datagramas encaminhados pela ponte, incluindo cabeçalhos e sondagens. A coluna video soma o vídeo enviado pelo WebRTC antes do limitador. As médias de referência consideram os últimos 10 s antes do limite. O início da recuperação exige três intervalos consecutivos de um segundo com ao menos 90% da referência. O campo fullRecovery aplica o mesmo critério ao teto agregado de 14,7 Mbps. Os tempos são aproximados, com amostragem de cerca de 250 ms. O campo stalled mede o maior trecho sem avanço do contador de quadros de cada camada. Uma pausa pode indicar suspensão adaptativa e não mede o tempo de tela congelada no receptor.

Para comparar o tamanho do buffer sem transporte, use o modo de movimento da seção anterior em 1080p60 com `--gpu-layers`, primeiro com `--original-vbv` e depois sem esse parâmetro. A opção anterior só está disponível em LayerBench.

## Primeiro, verificar o caminho de vídeo

Manter uma cópia da beta publicada. Compilar o transporte nativo e o EXE de avaliação juntos em um diretório separado. Um EXE com o transporte antigo não contém as novas funções de diagnóstico.

1. Em uma janela de manutenção, executar os testes nativos de camadas, os testes do desktop e a captura sintética local. Testar 720p30, 720p60, 1080p30 e 1080p60 no caminho anterior e na opção de GPU.
2. Para testar a GPU sem internet, usar o EXE de avaliação com `--test-color 3 --layers --gpu-layers`. Exigir **GPU ×3**, as três resoluções e progresso dos três contadores. Verificar também a falha parcial e a volta ao modo compatível na interface. Não contar um resultado de compatibilidade como GPU direta.
3. Confirmar que uma lacuna na camada média não interrompe as demais, que o retorno exige quadro-chave e que as três escolhas do receptor continuam independentes. Em 1080p60, conferir 1080p60, 720p30 e 360p20. Em 720p, conferir a resolução efetivamente negociada. A camada baixa usa um divisor inteiro e chega a 15 FPS com uma origem de 30 FPS. O mínimo de 720p30 se aplica ao perfil principal.
4. Simular 8 Mbps e depois remover a restrição apenas no ambiente de teste. Medir congelamentos, tempo para retomar vídeo e tempo para recuperar 90% do bitrate anterior por três segundos consecutivos. Meta de recuperação em até 10 s, sem encerrar a sala. Não alterar a rede do usuário.
5. Simular separadamente os limites de cota. Validar consentimento, recusa, saída, troca de espectador e retorno ao SFU. Sem consentimento, não deve sair uma oferta direta. Conferir que outra pessoa nunca recebe candidatos do espectador anterior.

## Partida reproduzível

Para medir apenas o impacto da captura e da codificação sem uma sala, use a compilação de laboratório com `LayerBench=true` em `dist/lab-game`. Execute o teste de cor com GPU nessa cópia para preparar o motor. O coletor `tests/game_layers.py` usa Python 3.11 ou posterior e a CLI portátil oficial `.work/PresentMon-2.6.1-x64.exe`. Passe o PID, o identificador da janela em decimal, o nome do executável e um número de série novo. A ordem inicial é `base compat3 gpu3`. Use `--round` e `--cases` para alternar as rodadas.

O jogo precisa estar em primeiro plano. O coletor espera até 90 s pelo foco, aguarda o aquecimento e mede 60 s por cenário. A captura via OBS usa somente a janela indicada e não inclui áudio. Não há gravação de vídeo, envio ou sala. Os resultados ficam em `.work/benchmark/game-<série>`. Só os arquivos JSON de execuções concluídas devem ser usados na comparação. A perda de foco invalida a rodada. Retome com outra série ou número de rodada.

Usar o mesmo replay local, trecho e câmera. Evitar uma partida ranqueada. Manter o mesmo limite de FPS, resolução, gráficos, driver, aplicativos em segundo plano e alimentação do PC. Aquecer o jogo e repetir cada cenário pelo menos três vezes, alternando a ordem a cada rodada. Registrar o modelo da GPU e se é integrada. Controlar a temperatura e rejeitar rodadas com atualização, carregamento de mapa, menu ou mudança de cena.

| Cenário | Condição |
|---|---|
| base | Jogo sem transmitir |
| single | ScreenShare com uma camada |
| compat3 | Três camadas pelo modo compatível |
| gpu3 | Três camadas com o indicador GPU ×3 |
| discord | Discord com a configuração mais próxima disponível |

No ScreenShare fixar primeiro 1080p60 e 11,5 Mbps na camada principal, mesma janela, mesmo áudio, sem perfil automático nem opção de detalhes. Nas três camadas, há até 3,2 Mbps adicionais. Repetir em outra série para 720p30 e 720p60 nos PCs modestos. Usar um espectador em um segundo aparelho na mesma qualidade. Anotar diferenças de codec, bitrate e resolução do Discord. Comparar a nitidez em uma rodada separada. Um teste com sala real requer autorização e consome cota do SFU.

## Coleta

O coletor espera uma cópia autorizada da [CLI do Intel PresentMon](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) em `.work`. Não baixa o programa e não pede elevação. Se faltar permissão para ETW, interromper a medição. Usar o PID do processo que renderiza a partida. Não usar uma captura compartilhada de todos os processos.

Exemplo de uma rodada, a executar somente na janela de testes acordada, a partir da pasta do desktop.

```powershell
./tests/Benchmark.ps1 -PresentMon .work/PresentMon.exe -GamePid 1234 -Scenario base -Round 1 -Series 1080p60
python tests/benchmark.py .work/benchmark/1080p60
```

O exemplo usa 20 segundos de preparação e 120 de captura. Cada arquivo de saída tem cenário e rodada próprios. Não publicar os CSVs brutos, pois podem incluir nomes de executáveis e identificadores de processos. O analisador imprime apenas agregados. Cada cenário deve ter sua referência **base** com o mesmo número de rodada. O jogo, o programa de transmissão e a sala devem estar preparados antes de iniciar o coletor.

## Métricas

- FPS médio igual a 1000 dividido pela média de tempo por quadro em ms. O 1% low usa a média dos tempos do 1% mais lento com arredondamento da quantidade para cima. O p99 é informado separadamente. Usa a cadeia de apresentação com mais quadros. Verificar manualmente se ela corresponde ao jogo.
- CPU em percentual da capacidade lógica da máquina. Memória privada em MiB. Uso de GPU pelo motor mais ocupado amostrado a cada três segundos, quando os contadores do Windows estão disponíveis. O número engloba o jogo e o aplicativo identificado pelo cenário e não corresponde a uma soma de todos os motores. Ausência do contador aparece como dado indisponível.
- O resultado usa medianas e diferenças percentuais entre rodadas pareadas. A meta em uma camada é perda inferior a 5% no FPS médio e a 10% no 1% low. Não promover o caminho novo a padrão sem verificar também qualidade, estabilidade e impacto no jogo em mais de um equipamento.
