Feature: Preview a purchasing decision and recover an approval

  @US-TB04 @E1
  Scenario: Pinning an eligible offer changes only the selected item
    Given a distributed scenario with a second eligible offer for one item
    When the analyst previews the distribution with that offer pinned
    Then the variant keeps the pinned offer and reports the difference from the automatic total

  @US-TB04 @E2
  Scenario: Pinning an offer with a failed requirement keeps the automatic result
    Given a distributed scenario with a noncompliant offer for one item
    When the analyst previews the distribution with that offer pinned
    Then the variant is rejected and the response identifies the affected item

  @US-TB10 @E1
  Scenario: A new manager session can regain the existing order
    Given a purchase request with two saved simulations using the same offers and different weights
    And the current simulation issued an order before the manager disconnected
    When a manager in a new session checks the current decision
    Then the outcome contains the previously issued order

  @US-TB10 @E2
  Scenario: A different unapproved run has an unconfirmed outcome
    Given a purchase request with two saved simulations using the same offers and different weights
    And the current simulation issued an order before the manager disconnected
    When a manager in a new session checks the previous decision
    Then the outcome is unconfirmed and contains no orders
