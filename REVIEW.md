# Regras de review

Valem para qualquer revisor, pessoa ou ferramenta, e para o proprio autor antes do commit. O comportamento esperado esta em [docs/BEHAVIOR.md](docs/BEHAVIOR.md).

## Origem do problema

Compare a branch com a `main` e reproduza cada problema nas duas. A origem define em qual branch ele e corrigido:

- **Introduzido:** nao acontece na `main`. E corrigido na propria branch, antes do merge.
- **Ja existia:** acontece na `main`. E corrigido em outra branch, criada a partir da `main`.
- **Ja existia e a branch piorou:** conta como existente, mas o achado diz em que lugar novo ele acontece ou por que acontece com mais frequencia.

Se nao der para reproduzir na `main`, diga isso e explique pelo codigo de onde o problema vem.

### Quando corrigir o que ja existia

A correcao vem antes do merge da branch em andamento se o problema for:

- um P1; ou
- um P2 que a branch piora, porque ele passa a acontecer em mais lugares ou com mais frequencia.

Nesses casos:

1. Faca commit do trabalho em andamento e crie uma branch a partir da `main`, so com a correcao e o teste dela.
2. Depois que o dono do projeto aprovar, junte a correcao na `main` em um unico commit.
3. Traga a `main` para a branch em andamento com `git merge main`. O rebase mudaria os commits ja citados no review.
4. Na branch em andamento, repita os passos do achado, inclusive no lugar novo, e rode as suites completas.

Os outros problemas que ja existiam nao impedem o merge e sao corrigidos depois.

## Formato de um achado

- **Titulo:** gravidade e o que esta errado, em uma frase.
- **Local:** arquivo e linha.
- **Origem:** uma das tres acima.
- **Passos:** o que fazer e o que aparece, comparado com o esperado.
- **Efeito:** o que o usuario perde ou ve de errado.
- **Correcao:** a sugestao mais simples que resolve.

Exemplo:

> **[P2] `Delete` apaga todas as linhas depois de desmarcar a ultima coluna**
> Local: `ViewportPaneWindow.cs:2793`. Origem: ja existia nos resultados e chegou a tabela.
> Passos: clicar no header, usar `Ctrl+clique` no mesmo header e apertar `Delete`. O documento fica vazio; nada deveria ser apagado.
> Efeito: perde o conteudo em memoria ate usar `Ctrl+Z`.
> Correcao: sem colunas selecionadas, limpar tambem as linhas.

## Gravidade

- **P1:** perda de dados sem volta, queda, travamento ou recurso principal quebrado.
- **P2:** resultado errado em um uso possivel, mesmo que raro.
- **P3:** resultado certo, mas com custo ou inconveniente desnecessario.

Um problema introduzido pela branch impede o merge em qualquer gravidade. Um que ja existia impede somente nos casos de "Quando corrigir o que ja existia".

## O que nao e achado

- Um comportamento descrito em `docs/BEHAVIOR.md`. Se ele parecer ruim, apresente como sugestao, separada dos achados.
- Um risco sem passos concretos para acontecer.
- Preferencia de estilo ou de nome sem efeito no uso ou na manutencao.

## Onde olhar com mais atencao

Estes pontos ja falharam ou sao faceis de quebrar. Teste as combinacoes, nao so o uso normal:

- **Selecao:** `Ctrl+clique` que desmarca, `Ctrl+A` depois de um duplo clique, linha selecionada fora da tela. Depois de cada uma, confira o que `Ctrl+C` copia e o que `Delete` apaga.
- **Codigo reaproveitado:** o mesmo codigo atende o viewer, a tabela e os resultados. Ao liga-lo em um lugar novo, repita nele as combinacoes dos outros.
- **Custo:** digitar em um Filter nao pode validar o parser nem compilar de novo as Regex do parser a cada tecla. Em logs grandes, ler e guardar somente o que sera usado.
- **Regras invalidas:** um parser ou uma lista invalida no arquivo de regras nao pode impedir a abertura do log, e a busca usa o mesmo texto do viewer.
- **Ordem dos eventos:** teclas durante uma leitura, copia pendente, arquivo que cresce ou e substituido e resultado que chega depois de outra acao.
- **Varias janelas:** fechar, restaurar e gravar configuracoes com outra instancia aberta.

## Antes do commit

O autor:

1. Revisa o proprio diff com estas regras, incluindo as combinacoes acima.
2. Escreve um teste para cada correcao e confirma que ele falha sem ela.
3. Roda `.\test-back.ps1` e `.\test-front.ps1` completos.
4. Atualiza `docs/BEHAVIOR.md` e o guia do app se o comportamento mudou.

## No fim do review

- Informe o que foi testado e o que nao foi, inclusive as suites que nao rodaram.
- Diga se a branch pode entrar na `main` e, se nao, quais achados faltam.
- Nao altere outros arquivos alem da copia do review, a menos que a correcao tenha sido pedida.

## Entrega do review

O revisor mostra o review completo no proprio chat e grava uma copia em `.local/reviews/<branch>.md`, com o nome da branch sem alteracao. Por exemplo, a branch `fix/cell-selection` usa `.local/reviews/fix/cell-selection.md`. A pasta `.local` e ignorada pelo git; crie as pastas que faltarem.

Se o revisor nao puder gravar arquivos, o agente que pediu o review grava a copia, sem mudar o texto. Se nenhum dos dois puder, o review e colado no chat de quem corrige, que grava a copia.

O arquivo comeca com a branch, o nome do revisor, o commit revisado e a data. Depois vem os achados, no formato acima, e o que foi testado.

Uma opiniao sobre a branch, como uma sugestao para simplificar o codigo, tambem vai para o arquivo, mesmo sem um review completo.

Com mais de um revisor na mesma branch, cada um acrescenta a sua parte, com o nome dele no titulo, o commit revisado e a data. Ninguem apaga nem muda o texto de outro revisor; as respostas sao acrescentadas abaixo dele.

Quem corrige:

1. Confere se o commit revisado ainda e o atual e reproduz cada achado.
2. Diz no chat se concorda com cada um, antes de corrigir.
3. Responde no mesmo arquivo, abaixo de cada achado ou sugestao: `Corrigido em <commit>`, `Fica para outra branch` ou `Nao procede`, com o motivo.

Em uma nova rodada, o revisor le as respostas, confere as correcoes e acrescenta o resultado a sua parte, sem apagar o que ja foi respondido. Um achado respondido so volta se a correcao falhar ou se houver um fato novo.
