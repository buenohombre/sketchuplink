require_relative 'base_object'
require_relative 'panel_color'

module SketchupLink
  # A container of panels and other PanelContainers (a SketchUp group with the
  # 'SketchupLink' attributes). Its children are groups inside its group; their
  # transformations are relative to it.
  #
  # Only a top-level container (at the model root) stores the PostgreSQL project
  # (project_id); nested containers belong to the project of their outermost container.
  class PanelContainer < BaseObject
    extend PanelColor

    attr_reader :name, :color, :project_id, :panel_ids, :container_ids

    # Restores a Ruby object from an existing group without touching its geometry.
    def self.from_entity(group, id:, container_id:)
      container = new(
        id: id,
        name: group.get_attribute(DICT_NAME, 'name') || group.name,
        color: group.get_attribute(DICT_NAME, 'color'),
        project_id: group.get_attribute(DICT_NAME, 'project_id'),
        container_id: container_id
      )
      container.bind_entity(group)
      container
    end

    def initialize(id:, name: nil, color: nil, project_id: nil, container_id: nil)
      super(id: id, container_id: container_id)
      @name = name || "PanelContainer #{id}"
      @color = normalize_color(color)
      @project_id = project_id
      @panel_ids = []
      @container_ids = []
    end

    def object_type
      'PanelContainer'
    end

    def save_attributes(group)
      super
      group.set_attribute(DICT_NAME, 'name', @name)
      group.set_attribute(DICT_NAME, 'color', @color)
      if @project_id
        group.set_attribute(DICT_NAME, 'project_id', @project_id)
      else
        group.delete_attribute(DICT_NAME, 'project_id')
      end
    end

    # The outermost container (itself at the model root).
    def root_container
      ancestors.first || self
    end

    # Direct children (panels and containers) that are registered.
    def children
      registry = SketchupLink.object_registry
      (@panel_ids + @container_ids).map { |id| registry.find(id) }.compact
    end

    # All nested objects, depth first.
    def descendants
      children.flat_map { |child| child.is_a?(PanelContainer) ? [child] + child.descendants : [child] }
    end

    # The PostgreSQL project of a top-level container. Must be called inside an operation.
    def assign_project(project_id, model = Sketchup.active_model)
      @project_id = project_id
      group = entity(model)
      group.set_attribute(DICT_NAME, 'project_id', project_id) if group
      ([self] + descendants).each { |object| SyncQueue.changed(object.id) }
    end

    # Creates the group in the parent container (or the model root). Must be called inside
    # an operation. SketchUp deletes empty groups, so the group gets a construction point
    # at its origin: an empty container survives and its origin stays visible.
    def create_sketchup_group(model = Sketchup.active_model, transformation: nil)
      group = parent_entities(model).add_group
      group.entities.add_cpoint(ORIGIN)
      group.transformation = transformation if transformation
      group.name = @name
      save_attributes(group)
      bind_entity(group)
      SketchupLink.observe_entities(group.entities)
      group
    end

    def register_panel(panel)
      raise ArgumentError, 'Expected a Panel.' unless panel.is_a?(Panel)

      @panel_ids << panel.id unless @panel_ids.include?(panel.id)
    end

    def register_container(container)
      raise ArgumentError, 'Expected a PanelContainer.' unless container.is_a?(PanelContainer)

      @container_ids << container.id unless @container_ids.include?(container.id)
    end

    def remove_child(id)
      @panel_ids.delete(id)
      @container_ids.delete(id)
    end

    # Moves a registered Panel or PanelContainer into this container, keeping its world
    # placement.
    def add(object, start_operation: true)
      raise ArgumentError, 'Expected a Panel or a PanelContainer.' unless object.is_a?(Panel) || object.is_a?(PanelContainer)
      return if object.container_id == @id

      previous = object.parent_container
      object.reparent(self, start_operation: start_operation)
      previous&.remove_child(object.id)
      object.is_a?(Panel) ? register_panel(object) : register_container(object)
      SyncQueue.changed(object.id)
    end

    # Moves the container with all its content into target (nil: to the model root).
    # SketchUp cannot move a group between contexts, so a new group is created there with
    # the same world placement, the children are moved into it, and the old group is erased.
    def reparent(target, start_operation: true)
      model = Sketchup.active_model
      validate_target_container!(target, model) if target
      state = placement_state

      work = lambda do
        model.start_operation("Move #{@name}", true) if start_operation
        begin
          old_group = entity(model)
          world = old_group ? world_transformation(model) : Geom::Transformation.new
          @container_id = target&.id
          @project_id = nil if target # nested containers take the project of their root
          create_sketchup_group(model, transformation: parent_world_transformation(model).inverse * world)
          # The new group has the same world placement, so children keep theirs.
          children.each { |child| child.reparent(self, start_operation: false) }
          if old_group
            old_group.erase! if old_group.valid?
          end
          model.commit_operation if start_operation
        rescue StandardError
          model.abort_operation if start_operation
          restore_placement_state(state)
          raise
        end
      end

      start_operation ? EditContext.with_container_closed(model, self, &work) : work.call
    end

    def erase(start_operation: true)
      model = Sketchup.active_model
      if start_operation
        group = entity(model)
        EditContext.exit_if_inside(model, group) if group
      end
      model.start_operation("Delete #{@name}", true) if start_operation
      begin
        erase_entity(model)
        model.commit_operation if start_operation
      rescue StandardError
        model.abort_operation if start_operation
        raise
      end
    end

    def update_properties(properties)
      properties = HashUtils.symbolize_keys(properties)
      allowed = %i[name color]
      unknown = properties.keys - allowed
      raise ArgumentError, "Unsupported properties: #{unknown.join(', ')}." unless unknown.empty?

      previous = [@name, @color]
      model = Sketchup.active_model
      work = lambda do
        model.start_operation("Update #{@name}", true)
        begin
          @name = properties[:name] if properties.key?(:name)
          @color = normalize_color(properties[:color]) if properties.key?(:color)
          group = entity(model)
          if group
            group.name = @name
            save_attributes(group)
          end
          refresh_panel_colors(model) if properties.key?(:color)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          @name, @color = previous
          raise
        end
      end

      if properties.key?(:color)
        EditContext.with_container_closed(model, self, &work)
      else
        work.call
      end
    end

    def to_h
      group = entity
      super.merge(
        name: @name,
        color: @color,
        project_id: @project_id,
        panel_ids: @panel_ids,
        container_ids: @container_ids,
        # Placement in the parent; child transformations are relative to this container.
        transformation: group ? group.transformation.to_a.map(&:to_f) : nil
      )
    end

    # Repaints the panels directly in this container. Must be called inside an operation.
    def refresh_panel_colors(model = Sketchup.active_model)
      @panel_ids.each do |panel_id|
        panel = SketchupLink.object_registry.find(panel_id)
        panel.rebuild_geometry(model) if panel.is_a?(Panel)
      end
    end

    def placement_state
      super.merge(project_id: @project_id)
    end

    def restore_placement_state(state)
      super
      @project_id = state.fetch(:project_id)
    end

    private

    def normalize_color(value)
      if value.nil?
        self.class.next_auto_color
      elsif value.is_a?(Array)
        raise ArgumentError, 'color must contain RGB values from 0 through 255.' unless value.length == 3

        rgb = value.map do |component|
          raise ArgumentError, 'color must contain RGB values from 0 through 255.' unless component.is_a?(Numeric)

          component.round.clamp(0, 255)
        end
        rgb.join(',')
      elsif value.is_a?(String)
        unless value.match?(/\A#[0-9A-Fa-f]{6}\z/) || value.match?(PanelColor::RGB_PATTERN)
          raise ArgumentError, 'color must be an RGB array or an HTML color such as #FF0000.'
        end

        value.upcase
      else
        raise ArgumentError, 'color must be an RGB array or an HTML color such as #FF0000.'
      end
    end
  end
end
