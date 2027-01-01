# Contratos de comportamento

Este documento e a referencia canonica para o comportamento implementado de parser e search no LogBlade. Ele descreve somente o que esta presente no codigo atual.

## Terminologia

- **Linha fisica**: linha lida diretamente do arquivo. Ela possui numero e offsets proprios no arquivo original.
- **Registro logico**: unidade entregue pelo parser. Normalmente corresponde a uma linha fisica, mas pode combinar varias linhas fisicas, como na reconstrucao de um JSON dividido.
- **Linha explicita**: linha produzida pelo texto final de um registro logico. Quebras `\r\n`, `\n` e `\r` geradas pelo parser separam linhas explicitas.
- **Segmento visual**: parte de ate 4096 caracteres criada apenas para desenhar uma linha longa no viewer principal. Segmentos visuais nao sao linhas novas e nao alteram a semantica do search.

## Responsabilidades entre back e front

O backend trabalha somente com registros logicos completos. Um source de registros entrega offsets, texto exibido, texto logico completo e, nos resultados de search, cells e headers. Resultados de search tambem preservam o numero da primeira linha fisica no descriptor e na coluna `#`. O source do viewer principal nao calcula numero de linha. Ele nao conhece segmentos de 4096 caracteres, selecao textual ou highlighting.

O front projeta esses registros em rows visuais. No viewer principal, ele separa newlines gerados pelo parser, preserva linhas vazias e divide cada linha explicita em segmentos de ate 4096 caracteres. Nos resultados de search, ele cria uma row por linha explicita aprovada, sem wrap de 4096. Highlighting, selecao, duplo clique e copia usam essa projecao e o texto logico completo fornecido pelo backend.

Navegacao entre registros consulta o source do backend. Navegacao entre segmentos do mesmo registro acontece somente na projecao do front.

## Sessoes de documentos

- `LogBlade.exe --session A.log "B com espacos.log"` abre uma janela por argumento. Aceita um ou mais arquivos, inclusive o mesmo caminho repetido. Cada janela nova segue a selecao normal por `FileNameRegex` e e gravada no lote desta instalacao ao fechar, se tiver carregado um arquivo com sucesso. Abrir nao fecha outras janelas nem altera as entradas pendentes.
- Cada fechamento substitui o que a proxima inicializacao sem argumentos restaura. `Ctrl+W` ou o `X` deixam somente a janela fechada, mesmo que ela tenha vindo de um lote ou de `--session`. `Ctrl+Shift+W` deixa as janelas fechadas por aquela operacao. Uma janela restaurada do lote tambem substitui, mesmo que a leitura do arquivo tenha falhado ou ainda esteja em curso. As demais janelas que nao carregaram um arquivo com sucesso nao substituem nada.
- A substituicao preserva as entradas de janelas que ainda estao sendo restauradas em um processo ativo. Se uma janela nao conseguiu reservar as entradas ao iniciar, ela sinaliza a restauracao pelo Windows, e nenhum fechamento remove entradas pendentes ate ela conseguir reserva-las, abandonar a restauracao ou encerrar.

## Coordenacao entre documentos

- `Ctrl+Shift+W` fecha todas as janelas desta instalacao, nos mesmos lugares em que `Ctrl+W` fecha apenas o documento atual. Primeiro reserva todas as janelas. Se uma recusar ou nao responder, nenhuma fecha e a janela de origem mostra o motivo.
- Com todas reservadas, cada janela e liberada e fecha pelo mesmo caminho do `Ctrl+W`. A janela de origem recebe o comando por ultimo. Texto colado fecha sem confirmacao.
- Cada janela que carregou um arquivo com sucesso grava a propria entrada no lote desta instalacao. A operacao tem um identificador, enviado com o comando de fechar: a primeira janela a gravar substitui as entradas pendentes e o identificador do lote, e as demais acrescentam as suas. Uma inicializacao sem argumentos restaura o lote. Janelas somente em memoria e arquivos cuja primeira leitura nao terminou nao entram no lote. Uma janela que ainda restaura o lote mantem sua entrada, inclusive durante a descoberta. Uma janela cuja restauracao individual nao terminou ou falhou entra no lote com o estado que ia restaurar. Se ela nao conseguiu reservar as entradas ao iniciar, tenta de novo antes de aceitar a operacao e a recusa se falhar outra vez.
- Depois da decisao, uma falha ao gravar afeta apenas a janela em que ocorreu: ela mostra o aviso `Retry`, `Close without saving` e `Cancel`, enquanto as outras fecham. Se cancelar, a janela continua aberta e fora do lote, exceto se ja fazia parte dele, e retoma a abertura e os avisos que aguardavam.
- Uma operacao por vez reserva os processos da mesma instalacao, usuario e sessao do Windows. A descoberta das janelas, o mutex e os pipes usam o mesmo identificador derivado da instalacao, do SID do usuario e da sessao. Cada processo recebe uma conexao local restrita ao usuario atual, incluindo o iniciador. A operacao so prossegue se todos responderem e a lista de participantes continuar igual. Se uma falha tiver encerrado a escuta de uma janela, a proxima operacao pede que ela a reinicie. Um processo encerrado deixa de participar. Se houver janelas com permissoes diferentes, como uma aberta como administrador, a operacao e recusada com esse motivo, sem ignorar nenhuma janela.
- Cada reserva bloqueia a principal, as Detached e as auxiliares registradas. O teclado e a roda do mouse sao descartados em todas elas, inclusive nos editores. A instancia recusa a reserva enquanto algum controle captura o mouse, sem interromper o arraste. Um dialogo aberto, nativo ou do proprio LogBlade, inclusive a janela de exportacao, tambem impede a reserva, mesmo atras de outra janela ou oculto pela minimizacao da principal. As buscas continuam e a apresentacao de uma abertura pendente aguarda a liberacao. Falhas ao abrir texto colado, editar o documento em memoria ou atualizar o tema sao registradas no log imediatamente, mas seus avisos tambem aguardam e aparecem um por vez.
- Alteracoes nao salvas no Highlighting, no editor de temas ou nos editores de regra e stage tambem recusam a reserva. A consulta nao abre avisos nem altera o rascunho. A recusa informa esse motivo, diferente do usado quando a janela esta ocupada.
- A liberacao reabilita apenas as janelas anteriormente habilitadas e recupera o foco quando possivel. Recusa, timeout, cancelamento ou desconexao liberam as reservas sem fechar documentos nem gravar configuracoes ou sessoes.

## Inicializacao sem argumentos

- Um lote de documentos desta instalacao tem prioridade sobre o candidato individual. Gravar uma janela no lote remove o candidato individual, e gravar um candidato individual remove as entradas pendentes do lote. A remocao ocorre somente depois da gravacao, e um mesmo bloqueio cobre as duas etapas: se duas janelas fecharem ao mesmo tempo, vale a ultima. Se a remocao falhar, o erro e registrado no log. Abrir um arquivo por argumento ou colar texto nao consome o lote.
- Cada entrada de `document-session-<instalacao>.json` identifica uma janela, nao um caminho. Duas janelas do mesmo log podem ter parsers, Filters, Detached, geometrias e posicoes diferentes. O lote nao armazena o conteudo dos logs.
- A janela e exibida enquanto os caminhos sao verificados em segundo plano. Um caminho lento nao bloqueia os demais. Arquivos removidos ou substituidos por diretorios sao descartados. Se todos tiverem desaparecido, abre `Untitled`. Falhas de acesso nao sao tratadas como exclusao.
- A inicializacao reserva todas as entradas desde a descoberta, e cada janela iniciada por ela assume a sua. A reserva vale enquanto o processo existir. A apresentacao do arquivo consome somente a versao reservada para aquela janela. Uma abertura manual durante a descoberta tem prioridade e libera as entradas. Outra inicializacao nao duplica entradas reservadas ou ja consumidas. Uma falha ao iniciar outra janela libera sua entrada, que continua pendente.
- Mover ou redimensionar a janela durante a descoberta preserva a geometria escolhida. Apenas minimizar nao descarta a geometria salva: a janela continua minimizada e usa a posicao, tamanho e estado salvos ao ser restaurada.
- Somente na restauracao automatica do lote, desde a descoberta, cada janela mantem apenas `Open...` disponivel na barra. Os Filters ficam bloqueados, assim como colar, salvar e exportar pelos atalhos. Ainda e possivel mover, redimensionar, minimizar ou fechar a janela, inclusive com `Ctrl+W`.
- `Open...`, `Ctrl+O` ou soltar outro arquivo na janela podem substituir a restauracao. Enquanto o seletor estiver aberto, a descoberta e a leitura podem terminar, mas as Detached e os erros de leitura aguardam o fechamento do seletor. Cancelar retoma a restauracao; escolher outro arquivo descarta o resultado anterior.
- Antes de exibir a leitura inicial de cada arquivo do lote, mesmo sem dialogo, o LogBlade ativa o monitor e confere em segundo plano a identidade, o tamanho e a data de gravacao do arquivo. Se a versao mudou ou nao puder ser comparada, rele a pagina inicial uma vez, considerando o offset salvo e a codificacao atual. Novas gravacoes seguem pelo monitor, sem reiniciar a abertura. Se o arquivo sumiu ou ficou inacessivel, a leitura antiga nao e exibida.
- O bloqueio termina quando o leitor inicial e o parser forem aplicados e os Filters e Detached forem restaurados. Nao espera a conclusao das buscas. Uma falha de leitura ou a ausencia de documentos tambem libera a janela. Aberturas explicitas, inclusive `--session`, e a restauracao individual nao usam esse bloqueio.
- Ao fechar normalmente uma janela restaurada do lote, volta ao lote o estado do ultimo arquivo carregado com sucesso naquela janela. Se a leitura inicial falhar ou ainda estiver em curso, volta o snapshot original. A gravacao e atomica e substitui as entradas pendentes. Fechar uma janela durante a descoberta, antes de ela receber um arquivo, nao altera o lote.
- Se a sessao nao puder ser gravada, `Retry` tenta gravar novamente, `Close without saving` fecha sem gravar esta janela e `Cancel` mantem a janela aberta. `Cancel` e a opcao padrao, inclusive para `Esc` e `X`. Uma falha nao substitui o arquivo existente.
- Se a leitura inicial terminar durante esse aviso, o resultado aguarda a decisao final, inclusive durante novas tentativas de gravacao. Cancelar o fechamento retoma a restauracao. Confirmar o fechamento descarta a leitura sem exibir Detached nem erros de leitura; uma gravacao bem-sucedida preserva o snapshot original.

### Restauracao individual

- Ao fechar sozinha uma janela fora do lote que abriu um arquivo com sucesso, seu caminho, parser e sessao passam a ser o candidato global de restauracao. A ultima janela com arquivo fechada vence; janelas somente em memoria preservam o candidato existente, sem gravar conteudo colado.
- `Ctrl+W` aciona o fechamento normal da janela principal a partir do viewer, de uma Detached, de `Row details`, do gerenciador de parsers ou dos editores de regra, stage, Highlighting e temas. Fecha as Detached do documento sem afetar outros documentos abertos.
- O fechamento resolve os editores do mais interno para o mais externo. Cancelar o aviso ou falhar ao validar ou salvar interrompe o fechamento. O Guide, a exportacao e os dialogos nativos nao encaminham esse atalho.
- Uma inicializacao sem argumentos restaura esse arquivo e exatamente a selecao de parser salva, inclusive `Choose a parser...`. Essa restauracao nao aplica `File name Regex`; se a regra salva nao existir mais, o arquivo abre sem parser.
- O `window-state.json` guarda `LastOpenedParserRuleId` junto do nome. A selecao acompanha o ID ao recarregar as regras e ao reabrir o arquivo, mesmo depois de renomear ou reordenar o parser em outra instancia. Um parser excluido nao e substituido por outro com o mesmo nome. Somente uma selecao antiga sem ID usa o nome, sem distinguir maiusculas de minusculas.
- Ao fechar o documento com o gerenciador de parsers aberto, a sessao usa a regra salva ativa no gerenciador, inclusive apos uma importacao. Sem regra ativa, reabre sem parser. A previa de um rascunho nao e salva.
- O GUID salvo pode ter ou nao hifens. Um ID invalido ou vazio restaura o arquivo sem parser, preservando o restante da sessao.
- O candidato e consumido somente depois que a abertura inicial termina com sucesso. Enquanto a janela restaurada permanece aberta, outra inicializacao sem argumentos abre como `Untitled`. Ao fechar, a janela restaurada grava novamente a sessao atual.
- Sao restaurados os Filters manuais e suas opcoes, as Detached e seus pontos de separacao, o layout, as larguras de colunas compativeis e as posicoes de leitura. Os Filters bloqueados vem do parser atual. Os resultados sao recalculados; texto do log, selecao, foco e progresso nao sao gravados. Se um registro salvo sumir do resultado, o pane abre no topo.
- O consumo verifica caminho, parser e identificador da sessao. Um candidato mais novo gravado por outra instancia durante o carregamento e preservado, mesmo que seja para o mesmo arquivo com o mesmo parser.
- Aberturas explicitas nao restauram a sessao. Estados antigos ou sem dados de sessao validos ainda restauram arquivo e parser.
- Falha de abertura mantem o candidato para nova tentativa. Caminho inexistente e removido e a janela abre como `Untitled`.

## Pipeline do parser

Cada regra local de `parser-rules.json` tem um `Id` (GUID). Editar, renomear ou mover preserva o ID; criar, duplicar, importar ou colar atribui um novo. O ID nao faz parte do formato `.lbp` nem do clipboard e e ignorado se recebido por esses meios.

Modos de stage desconhecidos sao rejeitados na validacao, importacao e colagem. Se uma regra local tiver um modo numerico desconhecido, ela continua disponivel para edicao, mas nao e aplicada ao log nem escolhida por `File name Regex`. As demais regras continuam utilizaveis.

Antes de exportar um `.lbp`, o gerenciador verifica as regras com a mesma validacao da importacao. Se alguma regra impedir a reimportacao do pacote inteiro, o aviso lista as regras com erro. `Cancel` (padrao) interrompe a exportacao antes de escolher o arquivo. `Export anyway` mantem todas as regras no pacote, inclusive as invalidas, sem alterar as regras locais. Pacotes validos nao exigem essa confirmacao.

O LogBlade le UTF-8 com ou sem BOM e UTF-16 ou UTF-32 LE/BE com BOM. Erros de codificacao e escapes Unicode invalidos no JSON interrompem a leitura sem regravar o arquivo. IDs ausentes, invalidos ou repetidos sao corrigidos sob bloqueio entre instancias; a primeira ocorrencia valida de cada ID e preservada. A migracao e as gravacoes usam substituicao atomica em UTF-8 sem BOM. A leitura nao regrava arquivos que ja possuem IDs validos. Se a migracao nao puder ser gravada, o arquivo original permanece intacto e regras sem ID persistido continuam utilizaveis pelo nome.

O bloqueio serializa as gravacoes, mas nao mescla edicoes simultaneas nem detecta conflitos. A ultima gravacao bem-sucedida substitui a lista inteira, mesmo quando cada instancia editou uma regra diferente. Recomenda-se editar as regras em uma instancia por vez.

Cada parser pode definir uma `File name Regex` opcional. Ao abrir um arquivo, o front compara o nome completo retornado por `Path.GetFileName`, incluindo a extensao, sem diferenciar maiusculas de minusculas. A correspondencia cobre o nome inteiro automaticamente; o usuario nao precisa adicionar `^` e `$`.

Os parsers sao avaliados na ordem exibida em `Configure Parser Rules`, e o primeiro match e selecionado. Sem match, a selecao atual e preservada. A selecao automatica ocorre em aberturas explicitas de arquivos, mas nao na restauracao sem argumentos descrita acima nem em fontes mantidas em memoria. Uma Regex invalida introduzida diretamente no JSON e ignorada para selecao automatica e registrada no log, sem impedir o uso manual do parser.

Com o gerenciador aberto, a abertura de outro arquivo parte da regra salva ativa nele. A selecao automatica atualiza tambem o gerenciador, para que fechar o gerenciador ou o documento preserve o parser aplicado. A previa anterior nao e aplicada ao novo arquivo; um rascunho aberto continua vinculado ao parser original.

Um parser novo ou editado aparece na lista do gerenciador assim que e salvo, mesmo com uma confirmacao ainda aberta. Alterar a lista em seguida, como ao duplicar ou remover outro parser, nao o descarta. Ao remover outro parser, a lista continua destacando o que esta ativo.

1. O arquivo e lido como linhas fisicas.
2. A cadeia de parser e executada antes de qualquer quebra visual.
3. O parser pode combinar linhas fisicas em um registro logico e pode produzir texto com varias linhas explicitas.
4. O backend entrega o registro logico completo ao front.
5. O viewer principal divide linhas explicitas longas em segmentos visuais de 4096 caracteres somente para exibicao. Com um stage `Table`, ele mostra uma linha por registro, sem dividir.

Quando uma cadeia possui um estagio JSON, os estagios anteriores podem extrair fragmentos de linhas fisicas consecutivas. Um JSON incompleto e acumulado sem separador ate ficar completo. O limite de um registro combinado e 4096 linhas fisicas ou 16 MiB de texto. Se a continuacao falhar, o JSON for invalido, o limite for excedido ou o arquivo terminar com o JSON incompleto, as linhas fisicas acumuladas sao preservadas como texto original.

Os campos que produzem texto (`Display` de Regex, template JSON e `Replacement` de Regex Replace) usam a mesma sintaxe de template: `$0`/`$1` para seletores numericos, `${name}` para grupos Regex ou caminhos JSON, `${upper:name}`/`${lower:name}` para transformacoes e `$$` para um dolar literal. Esses campos tambem interpretam `\n`, `\r`, `\t`, `\\` e escapes Unicode de quatro digitos (`\uFFFF`). `\\n` produz os caracteres literais `\n`, e escapes desconhecidos permanecem literais. Patterns de Regex e Filter nao passam por essa decodificacao.

O stage `Table` define uma Regex e as colunas de uma tabela. A Regex precisa ter os grupos `Key` e `Value`; cada match associa um valor a uma chave. `Columns` lista as chaves que viram colunas, na ordem desejada, separadas por virgula ou quebra de linha. As chaves diferenciam maiusculas de minusculas. Uma lista vazia ou com chaves repetidas e rejeitada. Uma chave que aparece varias vezes na linha tem os valores unidos por `; `, e uma chave ausente fica vazia.

`Table` precisa ser o ultimo stage e nao pode ser usado em um parser com stages Filter. Ele nao altera o texto recebido do stage anterior. Se uma regra local tiver um `Table` invalido, o arquivo abre sem as colunas e mantem o texto dos stages anteriores. Os Filters de uma regra local invalida nao aparecem e nao participam da busca, que usa o mesmo texto do viewer principal.

Com `Table`, o viewer principal mostra uma grade com as colunas do stage e, por ultimo, `Text`. A primeira coluna, fixa e vazia, fica no lugar do `#` dos resultados. A Regex e aplicada somente aos registros lidos para a tela, sem percorrer o log inteiro, e o resultado e reaproveitado enquanto o registro continua visivel. As quebras de linha de um registro aparecem como espacos.

`Names`, no editor do stage, escolhe uma lista de colunas. A lista da nomes as chaves e significados aos valores, que aparecem no cabecalho, nas celulas e no Preview. Sem definicao, aparece a chave ou o valor original. Em chaves repetidas, cada valor e trocado pelo seu significado. `Columns` continua usando as chaves.

As listas ficam em `column-lists.json`, ao lado de `parser-rules.json`, e podem ser usadas por varios parsers. A regra guarda somente o `ColumnListId`. `Edit Lists...` abre as listas em texto: `key=name` define uma coluna, e as linhas abaixo que comecam com espaco ou tab definem os valores dela, como `value=meaning`. Uma chave com valores pode ficar sozinha na linha, sem nome. O primeiro `=` separa os dois lados, maiusculas e minusculas sao diferentes, e linhas vazias sao ignoradas. Chaves sozinhas sem valores, valores sem `=`, chaves repetidas e valores repetidos na mesma coluna sao rejeitados com o numero da linha. Uma lista sem nenhuma coluna nao pode ser salva: `Save` mostra o erro e abre essa lista, com o cursor nas colunas.

Criar, alterar e excluir listas so tem efeito em `Save`, que grava todas de uma vez e atualiza a tabela aberta. Se o parser ainda nao tinha uma lista valida, ele passa a usar a que estava aberta na janela. Outras instancias leem as listas ao abrir o ComboBox de parser. As gravacoes seguem o bloqueio e a substituicao atomica das regras, e a ultima substitui o arquivo inteiro. Uma lista ausente ou invalida, ou um arquivo de listas ilegivel na abertura, nao impede abrir o log: a tabela mostra as chaves e os valores originais. O editor mostra `List not found` e mantem a referencia ate outra escolha. Exportar, importar, copiar e colar parsers levam somente o `ColumnListId`, sem a lista.

A grade seleciona celulas, colunas e linhas como os resultados. A primeira coluna, vazia, seleciona a linha inteira. A copia leva os nomes e significados exibidos, e `Text` leva o texto original. Exportar e usar Filters manuais consideram somente o texto. Ao trocar de parser, as linhas selecionadas sao mantidas; se as colunas exibidas mudarem, todas as colunas novas ficam selecionadas. Clicar em um resultado seleciona a linha na tabela e mantem as colunas que ja estavam selecionadas; sem selecao anterior, seleciona todas. A sessao salva a posicao de leitura e as larguras ajustadas; as larguras so voltam se os nomes exibidos forem os mesmos.

Um duplo clique sem `Ctrl` ou `Shift` em uma coluna do parser, ou na primeira coluna, abre `Row details`. `Enter` abre os detalhes da linha selecionada em qualquer coluna ou, sem selecao, da primeira linha visivel. A janela mostra todas as chaves do registro na ordem original, inclusive as que nao sao colunas, com `Key`, `Name`, `Value` e `Description`. `Name` so aparece quando a lista de colunas do parser define algum nome, e `Description`, quando define algum significado, mesmo que a linha atual nao use nenhum. `Value` mostra o valor original, e `Description` mostra o significado definido na lista de colunas, como `New order` para `D`, ou fica vazia. Cada repeticao de uma chave tem sua propria linha. As colunas tem a largura do conteudo das chaves visiveis, sem contar as que so aparecem ao rolar, e um valor longo deixa espaco para `Description`. Rolar, aumentar a altura da janela ou selecionar outra linha pode alargar uma coluna, mas nunca estreitar, e depois que o usuario ajusta uma coluna nenhuma muda sozinha, a menos que a lista mostre ou oculte `Name` ou `Description`. Mudar a largura da janela mantem as colunas, como nos outros panes. As barras de rolagem das chaves so aparecem quando ha algo a rolar, e a rolagem para na ultima chave. Se a barra horizontal aparecer ao navegar, a chave selecionada pela tecla ou o fim da lista continua visivel. Se uma coluna alargar ao navegar, a coluna selecionada tambem continua visivel, a menos que o usuario role para o lado. Abaixo fica o texto completo de `Text`, com as quebras de linha. Nele, `Ctrl+A` seleciona tudo sem rolar, e `Ctrl+C` ou `Ctrl+Insert` copia somente o texto, sem cores nem formatacao. Entre as chaves e o texto ha uma faixa com o mesmo botao dos Filters, que oculta ou mostra o texto. Arrastar a faixa muda a altura do texto e sempre deixa ao menos uma chave e uma linha do texto visiveis. O tamanho e a visibilidade do texto sao mantidos ate fechar a janela principal.

Existe uma unica janela de detalhes por janela principal, e ela nao bloqueia a principal. Ela acompanha a linha do ultimo clique ou tecla e os resultados clicados, mesmo com a tabela oculta, e fica vazia sem selecao. Rolar, selecionar tudo ou selecionar uma coluna nao muda a linha exibida. Quando o arquivo muda, a linha e lida de novo, mesmo fora da tela; se o registro nao estiver mais na mesma posicao, os detalhes ficam vazios. Ao abrir, o foco continua na tabela. Outro `Enter` leva o foco aos detalhes, onde `Tab` passa pelas chaves, pelo botao do texto e pelo texto, e `Enter` ou `Space` aciona o botao. `Esc`, nos detalhes, na tabela ou nos resultados, fecha a janela, que tambem fecha quando o viewer passa a mostrar um texto sem `Table`. A cada abertura, a largura da janela se ajusta as colunas, sem minimo e no maximo com a largura da tabela, com espaco para a barra vertical. Com a janela aberta, ela cresce junto com as colunas ate essa largura e nunca encolhe. Durante um arraste, cresce ao soltar. Se o usuario mudar a largura, ela e mantida ate fechar a janela. Um duplo clique na borda direita reajusta a janela e as colunas as chaves visiveis, como em uma nova abertura: ambas podem encolher, a largura escolhida para a janela ou para uma coluna e descartada, e as duas voltam a crescer sozinhas. A posicao e a altura sao mantidas ate fechar a janela principal, mas a janela sempre abre na area util de um monitor.

Todos os patterns Regex do Search, Filter, Table, stage Regex e Regex Replace usam o engine `NonBacktracking` com `CultureInvariant` e sem timeout. Grupos numerados e nomeados sao suportados, inclusive em replacements, mas construcoes incompativeis com `NonBacktracking`, como backreferences no pattern e lookarounds, sao rejeitadas na validacao.

A previa de um stage executa a cadeia inteira sobre a amostra original, com os mesmos registros do viewer. A quebra no fim da amostra nao cria outra linha. `Before` mostra somente o texto que chega ao stage.

O preview em tempo real so recria readers e reinicia searches quando o pipeline efetivo muda. Publicacoes repetidas da mesma configuracao e alteracoes apenas em nome, amostra ou propriedades ignoradas pelo modo do stage nao recalculam a janela principal.

## Falhas ao gravar configuracoes

- Uma falha ao salvar parsers, listas de colunas, destaques ou temas mostra o erro e mantem o editor aberto com as alteracoes. O LogBlade nao tenta de novo sozinho, mesmo que o arquivo esteja bloqueado so por um instante: o usuario ve o motivo e decide se salva outra vez. O conteudo novo vai para um arquivo temporario, que so entao substitui o original. Assim, uma falha preserva o que ja estava gravado.
- O estado das janelas e o lote de documentos sao a excecao, porque sao gravados sem que o usuario peca, em geral ao fechar. Se a substituicao do arquivo for bloqueada ou negada, o LogBlade faz ate cinco tentativas, com esperas de 10, 20, 40 e 80 ms entre elas. Uma falha ao ler o lote antes de gravar nao e repetida. Uma janela que nao carregou um arquivo le o ultimo log aberto para mante-lo; se essa leitura falhar, ela nao grava nada, e o ultimo log continua guardado. Se a gravacao falhar em uma janela individual, o log registra somente o erro, o estado dela nao e salvo e o fechamento continua. Ao fechar uma janela do lote, uma falha na leitura ou na substituicao mostra o aviso com `Retry`.

## Configuracoes nao salvas

- `Configure Highlighting`, `Add/Edit Parser Rule`, `Add/Edit Parser Stage` e `Column Lists` comparam seu estado atual com o estado exibido inicialmente. Alterar e restaurar exatamente os valores, a ordem, os estilos ou as cores nao deixa a configuracao pendente.
- Fechar uma configuracao pendente pelo `X`, `Alt+F4` ou `Esc` oferece `Save` para salvar, `Discard` para descartar e `Cancel` para continuar editando. Com um ComboBox aberto, `Esc` fecha somente a lista dele. Com foco em outra janela, como o Guide, `Esc` nao fecha a configuracao aberta. O aviso usa o tema atual, abre com foco em `Cancel` e permite navegar com `Tab` e `Shift+Tab`. No aviso, `Esc` e `X` equivalem a `Cancel`. Falhas ao abrir o aviso, validar ou gravar mantem o editor aberto.
- Uma configuracao aberta nao bloqueia a janela principal. Com foco nela, em uma Detached, no Guide, na referencia Regex ou em `Row details`, as teclas e os atalhos funcionam como sem a configuracao aberta. Com foco na configuracao, dos atalhos da principal so `Ctrl+W` e `Ctrl+Shift+W` valem.
- As configuracoes e a janela de exportacao ficam bloqueadas enquanto a principal mostra um aviso, uma confirmacao ou a janela de abrir ou salvar um arquivo.
- Nas janelas de configuracao, fechar um erro de validacao deixa o cursor no campo que precisa de correcao. No editor de temas, uma cor invalida de outro grupo tambem e selecionada. Trocar de janela e voltar, ou fechar uma janela aberta por elas, mantem o foco no controle que estava em uso. A excecao e salvar `Column Lists`, que leva o foco ao seletor de listas.
- O botao `Cancel` do proprio editor descarta diretamente, sem alerta. Campos usados apenas pelo preview e que nao fazem parte da configuracao persistida nao contam como alteracao.
- Ao encerrar o LogBlade, editores aninhados sao resolvidos do mais interno para o externo. Cancelar um alerta ou falhar ao salvar interrompe o encerramento da aplicacao.
- `Configure Parser Rules` nao mostra esse alerta porque suas operacoes sao persistidas imediatamente.

## Temas

- O botao de paleta abre as opcoes `Dark`, `Light` e `High contrast`, associadas a `dark-theme`, `light-theme` e `high-contrast-theme`, seguidas pelos temas personalizados em ordem alfabetica. A lista e recarregada a cada abertura e marca o tema ativo. A troca e imediata na janela principal e em todas as janelas auxiliares abertas no mesmo processo.
- Antes da troca, o tema de destino e validado, seus recursos GDI sao preparados e a escolha e persistida em `app-settings.json`. Qualquer falha preserva integralmente o tema atual.
- A troca reaplica title bars, controles nativos, ComboBoxes, tooltips, Rich Edit, panes, grids e janelas Detached sem recriar readers ou alterar parser, Filters, scroll, selecao ou highlighting.
- Cada cor de um `.lbt` aceita `#RRGGBB` ou `System:<name>`. `NativeMode` aceita `Dark`, `Light` ou `System`. Com `High contrast` selecionado, o LogBlade aplica `high-contrast-theme.lbt` quando o alto contraste do Windows esta ativo. Quando esta desligado ou nao pode ser consultado, usa a paleta embutida de fundo preto, texto branco, selecao amarela e links ciano. Mudancas do Windows reaplicam a paleta sem alterar a selecao nem regravar arquivos.
- Um arquivo de tema embutido ausente e criado sem alerta. Se estiver invalido, o LogBlade mostra o erro, preserva o conteudo original em um backup timestampado e restaura o arquivo com a paleta padrao completa. A execucao que encontrou o erro usa o fallback escuro embutido.
- Arquivos `.lbt` nao sao monitorados nem recarregados automaticamente. Para recarregar um tema, clique nele no menu rapido, mesmo se ja estiver marcado. Outras instancias abertas mantem seu proprio tema ate uma troca local ou nova inicializacao.
- `Configure themes...` lista os temas padrao e os `.lbt` personalizados. Os padroes sao somente leitura. `Duplicate` adiciona uma copia com nome unico marcada como `Unsaved` na lista do editor. A copia so vira um arquivo e aparece no menu rapido depois de salva. A copia de High contrast fixa as cores efetivamente exibidas.
- A previa valida atualiza todas as janelas sem gravar arquivos. `Save` grava apenas a paleta personalizada e mantem o editor aberto. Ao fechar, o ultimo tema valido e salvo fica ativo e e gravado em `app-settings.json` se a selecao mudou. Uma copia nova precisa ser salva antes de virar o tema ativo.
- `Cancel` descarta o rascunho e fecha o editor sem perguntar se deve salvar, mantendo a ultima selecao valida. Ao trocar de tema ou fechar pelo `X`, `Alt+F4`, `Esc` ou encerramento do app, o aviso permite salvar, descartar ou continuar editando. Ao trocar, salvar ou descartar leva a previa ao tema escolhido; ao fechar, salvar mantem a paleta editada e descartar mantem a ultima selecao valida sem o rascunho. Se a gravacao falhar, o editor fica aberto.
- `Delete` apaga definitivamente um tema personalizado salvo apos confirmacao. O editor permanece aberto e seleciona o primeiro tema valido seguinte ou, se nao houver, o anterior mais proximo. Sem tema valido, usa o Dark embutido. Se o tema excluido era o salvo para a proxima abertura, o substituto e gravado antes da exclusao.
- Edite `Name` e salve para renomear um tema personalizado. A mudanca pode ser salva junto com as cores, e so altera a selecao persistida antes de fechar se o tema renomeado ja estava selecionado no arquivo de configuracao. Temas padrao nao podem ser renomeados.
- Salvar ou renomear um tema existente verifica se os valores no arquivo ainda correspondem aos que o editor carregou. Se outra instancia mudou o tema, o editor mostra o conflito e mantem o rascunho aberto sem sobrescrever o arquivo.

### Estagios Filter

Um estagio `Filter` avalia cada linha explicita existente naquele ponto da cadeia. Linhas que nao satisfazem o pattern sao removidas; cada linha aprovada continua de forma independente pelos estagios seguintes. `Filter` suporta texto literal ou Regex, `Ignore case` e `Invert match`.

Os estagios de transformacao entre dois Filters pertencem ao nivel do primeiro Filter. Em `A -> Filter 1 -> B -> Filter 2 -> C`, o primeiro nivel mostra a saida de `B` e o segundo mostra a saida de `C`. Se uma transformacao posterior produzir varias linhas explicitas, todas continuam associadas a linha aprovada e repetem as capturas Regex do Filter que originou aquele nivel.

Reconstrucao de JSON entre varias linhas fisicas e permitida somente nos estagios anteriores ao primeiro Filter. Depois dele, um estagio JSON pode processar uma linha explicita que ja contenha um JSON completo, mas nunca acumula linhas fisicas ou linhas aprovadas diferentes.

Quando a regra efetiva possui Filters, o viewer principal fica oculto. Cada Filter aparece como um nivel fixo e bloqueado de search; buscas manuais aparecem abaixo desses niveis. Remover ou trocar para uma regra sem Filter restaura o viewer principal e remove somente os niveis fixos.

## Semantica do search

- O search recebe o texto final do parser, nunca os segmentos visuais de 4096 caracteres.
- Cada linha explicita e avaliada separadamente por search literal ou Regex.
- Somente linhas explicitas que satisfazem o search aparecem nos resultados.
- Se duas linhas explicitas do mesmo registro derem match, elas geram dois resultados distintos.
- Uma linha explicita maior que 4096 caracteres continua sendo um unico resultado de search.
- Uma Regex nao atravessa quebras de linha geradas pelo parser.
- Capturas Regex pertencem somente a linha explicita que deu match.
- `Invert match` tambem e avaliado separadamente para cada linha explicita.

Exemplo: se o parser produzir `ERROR\nfailed`, um search por `failed` retorna somente `failed`. Um search Regex por `ERROR\nfailed` nao retorna resultado.

## Searches em cascata

Cada nivel recebe somente os resultados aprovados pelo nivel anterior. A unidade preservada entre os niveis e a linha explicita, nao o registro logico inteiro.

Filters do parser formam um prefixo fixo da cascata. Searches manuais formam o sufixo editavel e recebem somente as linhas sobreviventes do ultimo Filter. Alterar um search manual inferior nao recalcula nem cancela os niveis fixos ja completos.

Um Filter manual pode destacar seu proprio nivel e todos os niveis inferiores em uma janela filha. Na principal, qualquer Filter manual pode iniciar uma branch. Em uma janela destacada, o primeiro botao retorna ou troca a branch com seu parent; os Filters seguintes podem iniciar branches aninhadas. Filters do parser permanecem na principal e nao podem ser destacados.

Cada branch reutiliza somente os resultados dos Filters ancestrais que aparecem antes de seu ponto de separacao. Controles e resultados nao sao duplicados: cada nivel pertence a uma unica janela. Processamento, progresso, erro, stale, scroll, selecao e ratios sao proprios da branch. Alterar um nivel reinicia somente a branch e os descendentes cujo caminho utiliza esse nivel; branches laterais permanecem intactas.

O primeiro botao de uma janela destacada executa `Reattach`, devolvendo a cadeia e toda a sua subarvore ao parent imediato quando ele nao possui uma continuacao naquele ponto. Se os dois lados possuem Filters, ele muda para `Swap with main` ou `Swap with parent` e troca somente os sufixos envolvidos e os descendentes que dependem deles, preservando as branches irmas e os resultados estaveis.

Fechar uma janela destacada pelo `X` informa quantas janelas descendentes serao removidas e, apos confirmacao, encerra toda a subarvore. Trocar ou configurar o parser preserva a arvore e reconstroi cada caminho a partir dos novos Filters fixos.

No exemplo `ERROR\nfailed`, se o primeiro nivel procurar `ERROR` e o segundo procurar `failed`, o segundo nivel nao encontra resultado: `failed` e uma linha irma do mesmo registro, mas nao passou pelo primeiro nivel.

Alterar um nivel inferior, continuar uma busca, processar append ou retomar um checkpoint deve preservar essa mesma identidade de linha explicita.

## Mapeamento ao arquivo original

- Todo resultado mantem os offsets e o numero da primeira linha fisica do registro logico original.
- Linhas explicitas do mesmo registro podem compartilhar esses offsets.
- `ExplicitRowIndex` distingue qual linha explicita gerou cada resultado.
- Navegacao e sincronizacao usam os offsets originais; selecao e exibicao usam tambem o indice da linha explicita.

## Edicao de conteudo em memoria

- Fontes abertas por arquivo permanecem somente leitura.
- Em uma fonte mantida em memoria, `Ctrl+Shift+V` adiciona o texto ao final. O texto vem do clipboard no momento do atalho ou, se houver uma copia valida ainda pendente no mesmo pane, do resultado exato dessa copia. Se a copia pendente falhar ou for cancelada, o append tambem e cancelado. Uma quebra CRLF e inserida entre os conteudos somente quando nenhum dos lados ja possui uma quebra na fronteira.
- Uma mudanca na sequencia do clipboard, inclusive ao copiar ou recortar num Filter, invalida a copia pendente de um pane sem cancelar sua navegacao. Um append novo sem copia pendente valida le o clipboard atual. Somente os appends ja vinculados recebem o texto dessa copia; se ela for cancelada, eles nao voltam a consultar o clipboard. Se a sequencia nao estiver disponivel, apenas o ID protege contra outra copia de pane; dados com renderizacao adiada so sao detectados quando a sequencia muda.
- `Del` remove as rows selecionadas no viewer principal ou em qualquer resultado de Filter, inclusive em branches destacadas. Selecao textual nao e removida.
- A exclusao usa os offsets do registro logico original. Linhas explicitas ou segmentos visuais do mesmo registro removem o registro original inteiro uma unica vez.
- Terminadores CR, LF e CRLF pertencentes as linhas removidas tambem sao eliminados. O encoding e o BOM da fonte sao preservados.
- Depois de qualquer edicao, parser e Filters sao recalculados sobre o novo conteudo. Append posiciona o viewer no final. Delete preserva a primeira linha visivel quando ela nao foi removida; caso contrario, posiciona na primeira linha restante no offset removido.
- Com foco no viewer ou em um resultado de Filter, `Ctrl+Z` desfaz somente o ultimo append ou delete da fonte em memoria. Os bytes originais e a posicao anterior sao restaurados, sem recuperar a selecao. Campos editaveis mantem o desfazer nativo. Abrir outra fonte limpa esse ponto de desfazer; nao ha refazer.
- `Del`, `Ctrl+Z` e `Ctrl+Shift+V` usam a mesma fila de edicoes do documento, mesmo quando acionados em panes ou Detached diferentes. A exclusao aguarda a selecao e so usa offsets da revisao em que foram calculados. O desfazer solicitado enquanto uma edicao esta pendente so pode desfazer aquela edicao, mesmo se ela falhar ou for cancelada.
- Cancelar a navegacao de um pane, por exemplo ao clicar em outra linha, cancela apenas a exclusao que ainda aguarda a selecao e o append cuja copia foi cancelada. A exclusao que ja capturou offsets mantem as linhas originais; o append com texto capturado e o desfazer com alvo valido continuam na fila do documento.
- Abrir ou colar outro documento na mesma janela cancela a fila anterior. Colar em outra janela nao muda a fila do documento original.

## Selecao e copia

- Nesta secao, o que vale para as colunas dos resultados vale tambem para a tabela do viewer principal. A diferenca e que selecionar na tabela nao sincroniza outros panes.
- Nos resultados, um clique seleciona uma celula, e arrastar ou usar `Shift` seleciona um intervalo. O header seleciona a coluna em todas as linhas, a primeira coluna seleciona a linha e o canto seleciona tudo. `Ctrl` adiciona ou remove linhas e colunas; ao remover a ultima coluna, nenhuma linha continua selecionada. Um duplo clique seleciona o texto de uma celula. Na tabela, ele abre os detalhes da linha nas colunas do parser e seleciona texto em `Text`.
- Com foco num pane, `Ctrl+Tab` percorre a principal e as Detached na ordem dos numeros, e `Ctrl+Shift+Tab` percorre no sentido inverso. O ciclo pula panes ocultos ou desabilitados e janelas minimizadas ou sem panes disponiveis.
- A partir de um Filter, os atalhos procuram um pane na direcao solicitada dentro da janela antes de passar para outra. Na barra superior, `Ctrl+Tab` entra no primeiro pane disponivel e `Ctrl+Shift+Tab` parte da ultima Detached elegivel. Sem outra janela elegivel, o ciclo continua local; sem nenhum pane disponivel, o foco nao muda.
- No viewer e nos resultados, `Up/Down` movem a selecao entre linhas. `Left/Right` rolam o viewer um caractere por vez ou movem a selecao entre colunas nos resultados.
- `Up/Down`, com ou sem `Shift`, partem da linha selecionada mesmo fora da tela. No viewer, um registro longo visivel pode rolar por segmento sem mudar a selecao; se estiver totalmente fora da tela, a seta busca o registro vizinho. Nos resultados, a primeira seta lateral em uma coluna com a borda oculta pode trazer a linha de volta e revelar a borda sem mudar a selecao.
- Ao navegar com as setas a partir de uma selecao fora da tela, o destino aparece na primeira linha visivel quando estava acima e na ultima quando estava abaixo, respeitando os limites do conteudo. Se o destino ja estava visivel, a rolagem vertical nao muda.
- `Alt` com uma seta rola apenas o pane focado. `Alt+Ctrl+Up/Down` vao ao comeco ou ao fim do conteudo e `Alt+Ctrl+Left/Right` vao as extremidades laterais. Esses atalhos nao modificam a selecao nem sincronizam outros panes.
- Quando o arquivo aberto muda, o viewer principal rele a tela na mesma posicao. Se a ultima linha estiver visivel, ele acompanha o fim do arquivo; subir uma unica linha ja segura a tela. Rolar ou ir ao fim enquanto o arquivo e relido nao descarta a mudanca. Ao executar um salto para o fim, o viewer consulta o tamanho atual do arquivo, mesmo que ainda nao tenha recebido o aviso de alteracao.
- A selecao do viewer principal guarda posicoes do arquivo. Se uma linha anterior mudar de tamanho, a linha selecionada fica fora da copia em vez de ser copiada pela metade.
- No mesmo pane, os atalhos de navegacao, selecao, copia e exclusao sao processados na ordem das teclas. Um clique que substitui a selecao, rolagem vertical pelo mouse ou troca de fonte descarta os comandos pendentes. A rolagem horizontal pelo mouse continua independente.
- Uma sincronizacao dos resultados nao substitui uma acao direta nem uma sincronizacao mais recente no pane de destino. A rolagem horizontal pelo mouse so conta como acao se mudar o deslocamento.
- `PgUp/PgDown` movem a selecao pela quantidade de linhas de dados de uma pagina, mesmo quando a origem esta fora da tela. Se o cursor estiver visivel, mantem sua altura quando possivel. Se estiver fora da tela, o destino aparece pela borda mais proxima ou sem rolagem se ja estiver visivel. Sem selecao, partem da primeira linha visivel. Nos extremos param no limite do conteudo e, nos resultados, conservam a coluna.
- `Shift+PgUp/PgDown` usam a mesma distancia e estendem a selecao a partir da ancora. Voltar em direcao a ancora reduz a selecao.
- `Alt+PgUp/PgDown` rolam uma pagina no pane focado sem mudar a selecao nem sincronizar outros panes. As demais combinacoes de modificadores com `PgUp/PgDown` nao tem acao nesses panes.
- `Home/End` e `Ctrl+Left/Right` vao as extremidades laterais no viewer sem mudar a selecao. Nos resultados, selecionam a primeira ou a ultima coluna de dados na mesma linha; com `Shift`, selecionam da coluna ancora ate o extremo e substituem o intervalo anterior ao inverter a direcao. `Home` e `Ctrl+Left` mostram o inicio da primeira coluna, mesmo quando ela ja esta selecionada. A linha volta pela borda mais proxima se estiver fora da tela, sem sincronizar outros panes. No viewer, `Shift+Home/End` nao tem acao.
- `Ctrl+Up/Down` e `Ctrl+Home/End` selecionam a primeira ou a ultima linha do conteudo, mantendo a coluna nos resultados. Com `Shift`, selecionam da ancora original ate o extremo; inverter a direcao substitui o intervalo anterior. `Alt+Home/End` rolam ate as bordas laterais e `Alt+Ctrl+Home/End` ate os extremos verticais, sem mudar a selecao nem sincronizar outros panes.
- Quebras de linha geradas pelo parser sao preservadas ao copiar o texto exibido. Ao copiar mais de uma coluna, elas viram espacos, para cada registro ocupar uma linha.
- Celulas copiadas sao separadas por tab. Linhas e colunas sem nenhum valor selecionado ficam fora da copia.
- Segmentos visuais de 4096 caracteres sao reunidos sem inserir quebras de linha.
- Ao copiar varias linhas ou resultados, cada item selecionado continua separado por uma quebra de linha do clipboard.
- Tabs continuam sendo convertidos em um espaco na copia.
- `Ctrl+Shift+C` inclui os headers correspondentes as colunas copiadas; no viewer sem tabela, equivale a `Ctrl+C`. Com texto selecionado em uma celula, inclui o header da coluna.
- Uma nova copia por teclado cancela as copias ainda pendentes nos paines da mesma instancia, sem cancelar a navegacao.

## Exportacao com Ctrl+S

- Com search ativo, incluindo uma regra de parser com Filter, `Ctrl+S` salva o ultimo nivel estavel da janela que possui o foco como TSV com cabecalho, `Text` e capturas, sem a coluna `#`.
- Sem search ativo, `Ctrl+S` salva todos os registros exibidos pelo parser. Newlines do parser sao preservados e segmentos visuais de 4096 caracteres nao criam quebras no arquivo.
- Sem parser, a exportacao usa o texto original decodificado. As saidas sao gravadas em UTF-8 com BOM e registros sao separados por CRLF.

## Exportacao configuravel com Ctrl+Shift+S

- `Ctrl+Shift+S` permite escolher o viewer principal e qualquer nivel estavel da raiz ou das branches destacadas como origem. Branches destacadas sao identificadas pelo numero global da janela.
- Searches em processamento ou stale nao sao oferecidos. Cada origem e clonada ao abrir a janela para que alteracoes posteriores da interface nao mudem a selecao exportada.
- A janela de exportacao nao bloqueia a principal nem as configuracoes. Ela e uma configuracao podem ficar abertas juntas, cada uma com suas teclas, e fechar ou confirmar uma nao espera a outra. Com foco fora dela, as teclas e os atalhos da principal funcionam como sem ela aberta, mas `Ctrl+Shift+S` nao abre outra exportacao e `Ctrl+Shift+W` e recusado com um aviso. Com foco nela, nenhum atalho da principal vale.
- Text grava somente `DisplayText`, preserva newlines do parser e nao inclui quebras dos segmentos visuais de 4096.
- TSV e CSV de Filter/search exportam `Text` e capturas, com row de headers opcional. A coluna `#` inicia desmarcada, mas pode ser incluida explicitamente. Quando houver capturas, `Text` tambem pode ser omitido. O viewer principal exporta somente os valores de `Text`, sem header ou numero de linha.
- TSV converte tabs e newlines internos em espacos. CSV preserva o valor e aplica escaping para virgulas, aspas e newlines.
- Todas as saidas usam UTF-8 com BOM e substituicao atomica do arquivo de destino.

## Manutencao

Qualquer mudanca nesses contratos deve atualizar este documento e os smoke tests correspondentes no mesmo trabalho. Em especial, os testes devem continuar cobrindo saida multiline, linhas maiores que 4096 caracteres, Regex e capturas por linha, `Invert match`, cascata, alteracao de nivel inferior e append.

Funcionalidades existentes somente em stash ou ainda planejadas nao fazem parte deste contrato.
